using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;
using TransitX.Services;
using TransitX.ViewModels;
using Xunit;

namespace TransitX.Tests;

internal static class RouteMapTesting
{
    /// <summary>A map service that plans from distance only, so tests never call the public road service.</summary>
    public static RouteMapService Create(PortalAccess access, IDbContextFactory<ApplicationDbContext> contexts)
    {
        var routing = Options.Create(new RoutingOptions { OsrmUrl = null });
        return new RouteMapService(access, contexts, new EstimatedDirections(routing), Options.Create(new CampusOptions()), routing);
    }

    public static StopDraft Stop(string name, double latitude, double longitude) =>
        new() { Name = name, Latitude = latitude, Longitude = longitude };
}

[Collection("Portal workflow tests")]
public sealed class RouteMapTests(WebApplicationFactory<Program> application) : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly GeoPoint AirUniversity = new(33.713944, 73.025864);

    [Fact]
    public void MorningRunsEndAtCampusAndReturnRunsVisitStopsInReverse()
    {
        int[] legs = [600, 300, 900];
        var morning = RouteTimetable.Build(new(7, 0), TripDirection.ToCampus, legs, dwellSeconds: 60);
        Assert.Equal([new(7, 0), new(7, 10), new(7, 16)], morning.Stops);
        Assert.Equal(new TimeOnly(7, 32), morning.Arrival);

        var evening = RouteTimetable.Build(new(14, 0), TripDirection.FromCampus, legs, dwellSeconds: 60);
        Assert.Equal([new(14, 32), new(14, 21), new(14, 15)], evening.Stops);
        Assert.Equal(new TimeOnly(14, 32), evening.Arrival);

        var overnight = RouteTimetable.Build(new(23, 50), TripDirection.ToCampus, [1200], dwellSeconds: 60);
        Assert.Equal(new TimeOnly(0, 10), overnight.Arrival);
    }

    [Theory]
    [InlineData(OperatingDays.Monday | OperatingDays.Tuesday | OperatingDays.Wednesday | OperatingDays.Thursday | OperatingDays.Friday, "Mon–Fri")]
    [InlineData(OperatingDays.Monday | OperatingDays.Wednesday, "Mon, Wed")]
    [InlineData(OperatingDays.Saturday | OperatingDays.Sunday, "Sat, Sun")]
    [InlineData((OperatingDays)127, "Every day")]
    public void OperatingDaysUseShortLabels(OperatingDays days, string expected) => Assert.Equal(expected, RouteTimetable.Days(days));

    [Fact]
    public void DistancesAndEstimatesUseTheEarthsCurvature()
    {
        var faizabad = new GeoPoint(33.6625, 73.0835);
        Assert.InRange(Geo.DistanceMeters(AirUniversity, faizabad), 7_000, 9_000);
        Assert.Equal(0, Geo.DistanceMeters(AirUniversity, AirUniversity), 3);
        Assert.False(Geo.IsValid(91, 0));
        Assert.False(Geo.IsValid(double.NaN, 0));

        var plan = EstimatedDirections.Plan([faizabad, AirUniversity], new RoutingOptions());
        Assert.Equal("estimate", plan.Source);
        var leg = Assert.Single(plan.LegSeconds);
        // About 10.5 km at 24 km/h with the detour factor: roughly 26 minutes.
        Assert.InRange(leg, 20 * 60, 32 * 60);
        Assert.Equal(2, plan.Path.Count);
    }

    [Fact]
    public async Task RoadRoutingReadsLegsAndFallsBackWhenTheServiceFails()
    {
        const string osrm = """
            {"code":"Ok","routes":[{"legs":[{"duration":600,"distance":5000},{"duration":120,"distance":900}],
            "geometry":{"type":"LineString","coordinates":[[73.01,33.70],[73.02,33.71],[73.025864,33.713944]]}}]}
            """;
        var options = Options.Create(new RoutingOptions { OsrmUrl = "https://osrm.example", BusTimeFactor = 1.5 });
        GeoPoint[] points = [new(33.70, 73.01), new(33.71, 73.02), AirUniversity];

        var road = new RoadDirections(new HttpClient(new StubHandler(HttpStatusCode.OK, osrm)), options, NullLogger<RoadDirections>.Instance);
        var plan = await road.PlanAsync(points);
        Assert.Equal("road", plan.Source);
        Assert.Equal([900, 180], plan.LegSeconds);
        Assert.Equal([5000, 900], plan.LegMeters);
        Assert.Equal(3, plan.Path.Count);

        var failing = new RoadDirections(new HttpClient(new StubHandler(HttpStatusCode.ServiceUnavailable, "")), options, NullLogger<RoadDirections>.Instance);
        var fallback = await failing.PlanAsync(points);
        Assert.Equal("estimate", fallback.Source);
        Assert.Equal(2, fallback.LegSeconds.Count);

        var wrongLegs = new RoadDirections(new HttpClient(new StubHandler(HttpStatusCode.OK, osrm)), options, NullLogger<RoadDirections>.Instance);
        Assert.Equal("estimate", (await wrongLegs.PlanAsync([points[0], points[2]])).Source);
    }

    [DatabaseFact]
    public async Task DriversPlanTheirRouteAndStudentsGetTheNearestStop()
    {
        await using var session = await AdminTestSession.CreateAsync(application.Services);
        var db = session.Database;
        var token = Guid.NewGuid().ToString("N");
        // The driver's own route starts as a draft; the other route is already in service.
        var route = new TransportRoute
        {
            RouteName = $"Map route {token}", StartPoint = "G-9", EndPoint = "Air University", Approval = ApprovalStatus.Draft, IsActive = false
        };
        var otherRoute = new TransportRoute { RouteName = $"Map other {token}", StartPoint = "Faizabad", EndPoint = "Air University" };
        db.AddRange(route, otherRoute);
        await db.SaveChangesAsync();
        db.RouteStops.Add(new RouteStop { RouteId = otherRoute.Id, StopName = "Faizabad", StopOrder = 1, Latitude = 33.6625, Longitude = 73.0835 });
        await db.SaveChangesAsync();
        var emails = new[] { $"map-driver-{token}@example.test", $"map-stranger-{token}@example.test",
            $"map-near-{token}@example.test", $"map-far-{token}@example.test" };
        var provision = new AccountProvisioning(session.Access, session.Scopes);
        var office = new RouteManagement(session.Access, session.Contexts);

        try
        {
            foreach (var (email, index) in emails.Select((email, index) => (email, index)))
            {
                var isDriver = index < 2;
                Assert.Empty(await provision.CreateAsync(new AccountInput
                {
                    Role = isDriver ? PortalRoles.Driver : PortalRoles.Student, FullName = "Map test user", Email = email,
                    Password = $"Test!{Guid.NewGuid():N}9a", LicenseNumber = $"M{index}-{token}", RegistrationNumber = $"M{index}-{token}",
                    RouteId = otherRoute.Id, Department = "Computing", Semester = 4
                }));
            }

            // Read without tracking: the cleanup deletes these rows directly, and tracked copies would be deleted twice.
            var driver = await db.Drivers.AsNoTracking().Include(record => record.User).SingleAsync(record => record.User.Email == emails[0]);
            var stranger = await db.Drivers.AsNoTracking().Include(record => record.User).SingleAsync(record => record.User.Email == emails[1]);
            var near = await db.Students.AsNoTracking().Include(record => record.User).SingleAsync(record => record.User.Email == emails[2]);
            var far = await db.Students.AsNoTracking().Include(record => record.User).SingleAsync(record => record.User.Email == emails[3]);
            await db.Drivers.Where(record => record.Id == driver.Id).ExecuteUpdateAsync(update => update.SetProperty(record => record.RouteId, route.Id));
            var weekdays = OperatingDays.Monday | OperatingDays.Tuesday | OperatingDays.Wednesday | OperatingDays.Thursday | OperatingDays.Friday;
            db.Schedules.AddRange(
                new Schedule { RouteId = route.Id, DepartureTime = new(7, 0), ExpectedArrivalTime = new(8, 0), OperatingDays = weekdays },
                new Schedule
                {
                    RouteId = route.Id, DepartureTime = new(14, 0), ExpectedArrivalTime = new(15, 0), OperatingDays = weekdays,
                    Direction = TripDirection.FromCampus
                });
            await db.SaveChangesAsync();

            var driving = RouteMapTesting.Create(await session.AccessForAsync(driver.User), session.Contexts);
            var outsider = RouteMapTesting.Create(await session.AccessForAsync(stranger.User), session.Contexts);
            var nearStudent = RouteMapTesting.Create(await session.AccessForAsync(near.User), session.Contexts);
            var farStudent = RouteMapTesting.Create(await session.AccessForAsync(far.User), session.Contexts);

            Assert.Equal(route.Id, (await driving.GetDriverRouteAsync())?.RouteId);
            Assert.Null(await outsider.GetDriverRouteAsync());
            Assert.NotEmpty(await driving.AddStopAsync(route.Id, new StopDraft { Name = "Not placed" }));
            Assert.NotEmpty(await driving.AddStopAsync(route.Id, RouteMapTesting.Stop("Lahore", 31.52, 74.35)));
            Assert.Empty(await driving.AddStopAsync(route.Id, RouteMapTesting.Stop("G-9 Markaz", 33.6866, 73.0290)));
            Assert.Empty(await driving.AddStopAsync(route.Id, RouteMapTesting.Stop("G-10 Markaz", 33.6766, 73.0130)));
            Assert.Empty(await driving.AddStopAsync(route.Id, RouteMapTesting.Stop("F-10 Markaz", 33.6950, 73.0120)));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                outsider.AddStopAsync(route.Id, RouteMapTesting.Stop("Intruder", 33.70, 73.02)));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                nearStudent.AddStopAsync(route.Id, RouteMapTesting.Stop("Intruder", 33.70, 73.02)));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                RouteMapTesting.Create(session.Access, session.Contexts).AddStopAsync(route.Id, RouteMapTesting.Stop("Office", 33.70, 73.02)));

            var map = await driving.GetAsync(route.Id);
            Assert.NotNull(map);
            Assert.True(map.CanEdit);
            Assert.True(map.IsPlanned);
            Assert.Equal("estimate", map.TimingSource);
            Assert.Equal(["G-9 Markaz", "G-10 Markaz", "F-10 Markaz"], map.Stops.Select(stop => stop.Name));
            Assert.Equal(3, map.LegSeconds!.Count);
            var morning = Assert.Single(map.Schedules, schedule => schedule.Direction == TripDirection.ToCampus);
            Assert.Equal(new TimeOnly(7, 0), morning.StopTimes[0]);
            var expected = RouteTimetable.Build(new(7, 0), TripDirection.ToCampus, map.LegSeconds, 60).Arrival;
            Assert.Equal(expected, morning.Arrival);
            Assert.Equal(expected, await db.Schedules.Where(schedule => schedule.RouteId == route.Id && schedule.Direction == TripDirection.ToCampus)
                .Select(schedule => schedule.ExpectedArrivalTime).SingleAsync());
            var evening = Assert.Single(map.Schedules, schedule => schedule.Direction == TripDirection.FromCampus);
            Assert.True(evening.StopTimes[2] < evening.StopTimes[0], "Return runs reach the last stop first.");

            Assert.Empty(await driving.MoveStopAsync(route.Id, map.Stops[2].Id, earlier: true));
            Assert.Equal(["G-9 Markaz", "F-10 Markaz", "G-10 Markaz"], (await driving.GetAsync(route.Id))!.Stops.Select(stop => stop.Name));

            // With the driver's home set, the morning run leaves home at the departure time and reaches stop 1 later.
            Assert.Empty(await driving.SetDriverHomeAsync(33.6680, 72.9960));
            var fromHome = (await driving.GetAsync(route.Id))!;
            Assert.Equal(4, fromHome.LegSeconds!.Count);
            var homeMorning = Assert.Single(fromHome.Schedules, schedule => schedule.Direction == TripDirection.ToCampus);
            Assert.Equal(3, homeMorning.StopTimes.Count);
            Assert.True(homeMorning.StopTimes[0] > new TimeOnly(7, 0));
            Assert.Equal(RouteTimetable.Build(new(7, 0), TripDirection.ToCampus, fromHome.LegSeconds, 60).Arrival, homeMorning.Arrival);
            var homeEvening = Assert.Single(fromHome.Schedules, schedule => schedule.Direction == TripDirection.FromCampus);
            Assert.True(homeEvening.Arrival > homeEvening.StopTimes[0], "Evening runs end at the driver's home.");

            // A road plan fetched by the editor's browser is checked, then saved while the stops still match.
            var points = RouteMapService.RoadPoints((await driving.GetAsync(route.Id))!)!;
            Assert.Equal(5, points.Count);
            var browserPlan = OsrmResponse(points, metersFactor: 1.3, metersPerSecond: 9);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => outsider.UseBrowserRoadPlanAsync(route.Id, points, browserPlan));
            Assert.NotEmpty(await driving.UseBrowserRoadPlanAsync(route.Id, points, OsrmResponse(points, metersFactor: 1.3, metersPerSecond: 400)));
            Assert.NotEmpty(await driving.UseBrowserRoadPlanAsync(route.Id, points, "{\"code\":\"Ok\""));
            Assert.Contains(await driving.UseBrowserRoadPlanAsync(route.Id, [new(33.70, 73.00), .. points.Skip(1)], browserPlan),
                error => error.Contains("stops changed", StringComparison.Ordinal));
            Assert.Equal("estimate", (await driving.GetAsync(route.Id))!.TimingSource);
            Assert.Empty(await driving.UseBrowserRoadPlanAsync(route.Id, points, browserPlan));
            var roadMap = (await driving.GetAsync(route.Id))!;
            Assert.Equal("road", roadMap.TimingSource);
            Assert.Equal(points.Count, JsonSerializer.Deserialize<double[][]>(roadMap.PathJson!)!.Length);

            // Students are assigned only to stops on approved routes.
            Assert.Empty(await driving.SubmitRouteAsync(route.Id));
            Assert.Empty(await office.ApproveAsync(route.Id));

            Assert.NotEmpty((await nearStudent.SetHomeAsync(31.52, 74.35)).Errors);
            var saved = await nearStudent.SetHomeAsync(33.6770, 73.0140);
            Assert.Empty(saved.Errors);
            Assert.Contains("G-10 Markaz", saved.Notice);
            var nearRoute = await nearStudent.GetStudentAsync();
            Assert.NotNull(nearRoute);
            Assert.Equal("G-10 Markaz", nearRoute.Stop?.Name);
            Assert.InRange(nearRoute.WalkMeters!.Value, 1, 400);
            Assert.Null(await nearStudent.GetAsync(otherRoute.Id));
            Assert.True(nearRoute.Map.HasStart);
            Assert.Null(nearRoute.Map.Start);

            Assert.Empty((await farStudent.SetHomeAsync(33.6600, 73.0850)).Errors);
            Assert.Equal(otherRoute.Id, await db.Students.Where(record => record.Id == far.Id).Select(record => record.RouteId).SingleAsync());
            Assert.Equal("Faizabad", (await farStudent.GetStudentAsync())?.Stop?.Name);

            // While the driver changes an approved route, its riders keep their route; approval gives them new stops.
            var g10 = nearRoute.Stop!.Id;
            Assert.NotEmpty(await driving.DeleteStopAsync(route.Id, g10));
            Assert.Empty(await driving.ReopenRouteAsync(route.Id));
            Assert.Empty(await driving.DeleteStopAsync(route.Id, g10));
            var afterDelete = await db.Students.Where(record => record.Id == near.Id)
                .Select(record => new { record.RouteId, record.StopId }).SingleAsync();
            Assert.Equal((route.Id, (int?)null), (afterDelete.RouteId, afterDelete.StopId));
            Assert.Empty(await driving.SubmitRouteAsync(route.Id));
            Assert.Empty(await office.ApproveAsync(route.Id));
            var reassigned = await db.Students.Where(record => record.Id == near.Id).Select(record => record.StopId).SingleAsync();
            Assert.NotNull(reassigned);
            Assert.NotEqual(g10, reassigned);
            Assert.True(await db.Notifications.AnyAsync(notice => notice.UserId == near.UserId && notice.Title == "Your stop changed"));

            await nearStudent.ClearHomeAsync();
            var cleared = await db.Students.Where(record => record.Id == near.Id)
                .Select(record => new { record.HomeLatitude, record.HomeLongitude, record.StopId }).SingleAsync();
            Assert.Equal((null, null, null), (cleared.HomeLatitude, cleared.HomeLongitude, cleared.StopId));

            await using var direct = await session.Contexts.CreateDbContextAsync();
            direct.RouteStops.Add(new RouteStop { RouteId = route.Id, StopName = "Half placed", StopOrder = 90, Latitude = 33.7 });
            await Assert.ThrowsAsync<DbUpdateException>(() => direct.SaveChangesAsync());
        }
        finally
        {
            foreach (var email in emails)
            {
                var user = await session.Users.FindByEmailAsync(email);
                if (user is null) continue;
                await db.Drivers.Where(record => record.UserId == user.Id).ExecuteDeleteAsync();
                await db.Students.Where(record => record.UserId == user.Id).ExecuteDeleteAsync();
                await db.Notifications.Where(notice => notice.UserId == user.Id).ExecuteDeleteAsync();
                Assert.True((await session.Users.DeleteAsync(user)).Succeeded);
            }

            // Office notices name the route; remove them so real administrators never see test routes.
            await db.Notifications.Where(notice => notice.Body.Contains(token)).ExecuteDeleteAsync();
            await db.Schedules.Where(schedule => schedule.RouteId == route.Id || schedule.RouteId == otherRoute.Id).ExecuteDeleteAsync();
            await db.RouteStops.Where(stop => stop.RouteId == route.Id || stop.RouteId == otherRoute.Id).ExecuteDeleteAsync();
            await db.Routes.Where(record => record.Id == route.Id || record.Id == otherRoute.Id).ExecuteDeleteAsync();
        }
    }

    [Theory]
    [InlineData(3, "10 m")]
    [InlineData(444, "440 m")]
    [InlineData(994, "990 m")]
    [InlineData(996, "1.0 km")]
    [InlineData(2349, "2.3 km")]
    public void WalkingDistancesAreRounded(double meters, string expected) => Assert.Equal(expected, RouteMapService.Walk(meters));

    [Fact]
    public void BrowserRoadPlansAreDecodedAndChecked()
    {
        // The example from the encoded polyline format's documentation.
        var decoded = Osrm.Decode("_p~iF~ps|U_ulLnnqC_mqNvxq`@");
        Assert.Equal(3, decoded.Length);
        Assert.Equal(-120.2, decoded[0][0], 5);
        Assert.Equal(38.5, decoded[0][1], 5);
        Assert.Equal(-126.453, decoded[2][0], 5);
        Assert.Equal(43.252, decoded[2][1], 5);
        Assert.Throws<FormatException>(() => Osrm.Decode("_p~iF~ps|U_"));

        GeoPoint[] points = [new(33.6866, 73.0290), new(33.6950, 73.0120), new(33.713944, 73.025864)];
        var campus = points[^1];
        using var json = JsonDocument.Parse(OsrmResponse(points, metersFactor: 1.3, metersPerSecond: 10));
        var plan = Osrm.Parse(json.RootElement, points.Length, busTimeFactor: 1.25);
        Assert.Equal("road", plan.Source);
        Assert.Equal(points.Length, plan.Path.Count);
        Assert.Equal(Math.Round(points[0].Longitude, 5), plan.Path[0][0]);
        Assert.True(Osrm.IsPlausible(points, plan, campus, radiusKm: 60));

        Assert.False(Osrm.IsPlausible(points, plan with { LegSeconds = [1, 1] }, campus, 60), "Faster than any bus.");
        Assert.False(Osrm.IsPlausible(points, plan with { LegMeters = [10, 10] }, campus, 60), "Shorter than the straight line.");
        Assert.False(Osrm.IsPlausible(points, plan with { LegMeters = [500_000, 500_000] }, campus, 60), "A huge detour.");
        Assert.False(Osrm.IsPlausible(points, plan with { LegSeconds = [100] }, campus, 60), "Wrong number of legs.");
        Assert.False(Osrm.IsPlausible(points, plan with { Path = [[74.35, 31.52], [73.02, 33.70]] }, campus, 60), "Line leaves the area.");
    }

    /// <summary>An OSRM-style response through the points, with an encoded line and believable or absurd leg values.</summary>
    internal static string OsrmResponse(IReadOnlyList<GeoPoint> points, double metersFactor, double metersPerSecond)
    {
        var legs = points.Zip(points.Skip(1), (from, to) => Geo.DistanceMeters(from, to) * metersFactor)
            .Select(meters => new { distance = meters, duration = meters / metersPerSecond });
        return JsonSerializer.Serialize(new { code = "Ok", routes = new[] { new { geometry = Encode(points), legs } } });
    }

    private static string Encode(IEnumerable<GeoPoint> points)
    {
        var text = new System.Text.StringBuilder();
        int lastLatitude = 0, lastLongitude = 0;
        foreach (var point in points)
        {
            int latitude = (int)Math.Round(point.Latitude * 1e5), longitude = (int)Math.Round(point.Longitude * 1e5);
            Write(latitude - lastLatitude);
            Write(longitude - lastLongitude);
            (lastLatitude, lastLongitude) = (latitude, longitude);
        }

        return text.ToString();

        void Write(int value)
        {
            var bits = value < 0 ? ~(value << 1) : value << 1;
            while (bits >= 0x20)
            {
                text.Append((char)((0x20 | (bits & 0x1f)) + 63));
                bits >>= 5;
            }

            text.Append((char)(bits + 63));
        }
    }

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }
}
