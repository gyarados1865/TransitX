using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;

namespace TransitX.Services;

/// <summary>
/// Route maps: stops placed on the map, the road plan and timetable worked out from them, and each student's private home pin
/// with the nearest stop it assigns. Administrators edit any route; a driver edits only the route assigned to them.
/// </summary>
public sealed class RouteMapService(
    PortalAccess access, IDbContextFactory<ApplicationDbContext> contexts, IRouteDirections directions,
    IOptions<CampusOptions> campusOptions, IOptions<RoutingOptions> routingOptions)
{
    public const int MaxStops = 25;

    private CampusOptions Campus => campusOptions.Value;
    private GeoPoint CampusPoint => new(Campus.Latitude, Campus.Longitude);
    public int DwellSeconds => routingOptions.Value.DwellSeconds;

    public async Task<RouteMapData?> GetAsync(int routeId)
    {
        var (userId, role) = await access.RequireAnyRoleAsync(PortalRoles.Admin, PortalRoles.Driver, PortalRoles.Student);
        await using var db = await contexts.CreateDbContextAsync();
        var canEdit = role == PortalRoles.Admin || (role == PortalRoles.Driver && await DrivesAsync(db, userId, routeId));
        if (!canEdit && !(role == PortalRoles.Student &&
            await db.Students.AnyAsync(student => student.UserId == userId && student.RouteId == routeId)))
        {
            return null;
        }

        return await ReadAsync(db, routeId, canEdit);
    }

    /// <summary>The route assigned to the signed-in driver, or null when the office has not assigned one.</summary>
    public async Task<RouteMapData?> GetDriverRouteAsync()
    {
        var userId = await access.RequireRoleAsync(PortalRoles.Driver);
        await using var db = await contexts.CreateDbContextAsync();
        var routeId = await db.Drivers.Where(driver => driver.UserId == userId && driver.IsActive)
            .Select(driver => driver.RouteId).SingleOrDefaultAsync();
        return routeId is int id ? await ReadAsync(db, id, canEdit: true) : null;
    }

    public Task<IReadOnlyList<string>> AddStopAsync(int routeId, StopDraft draft) => EditAsync(routeId, async db =>
    {
        var errors = Validate(draft, requirePoint: true);
        if (errors.Count > 0) return errors;
        var orders = await db.RouteStops.Where(stop => stop.RouteId == routeId).Select(stop => stop.StopOrder).ToListAsync();
        if (orders.Count >= MaxStops) return [$"A route can have at most {MaxStops} stops."];
        db.RouteStops.Add(new RouteStop
        {
            RouteId = routeId,
            StopName = draft.Name.Trim(),
            LocationDescription = Clean(draft.Location),
            StopOrder = orders.Count == 0 ? 1 : orders.Max() + 1,
            Latitude = Round(draft.Latitude),
            Longitude = Round(draft.Longitude)
        });
        return [];
    });

    public Task<IReadOnlyList<string>> UpdateStopAsync(int routeId, StopDraft draft) => EditAsync(routeId, async db =>
    {
        var errors = Validate(draft, requirePoint: false);
        if (errors.Count > 0) return errors;
        var stop = await db.RouteStops.SingleOrDefaultAsync(record => record.RouteId == routeId && record.Id == draft.Id);
        if (stop is null) return ["The stop was not found on this route."];
        stop.StopName = draft.Name.Trim();
        stop.LocationDescription = Clean(draft.Location);
        if (draft.Latitude is not null)
        {
            stop.Latitude = Round(draft.Latitude);
            stop.Longitude = Round(draft.Longitude);
        }

        return [];
    });

    public Task<IReadOnlyList<string>> MoveStopPointAsync(int routeId, int stopId, double latitude, double longitude) =>
        EditAsync(routeId, async db =>
        {
            var errors = ValidatePoint(latitude, longitude);
            if (errors.Count > 0) return errors;
            var stop = await db.RouteStops.SingleOrDefaultAsync(record => record.RouteId == routeId && record.Id == stopId);
            if (stop is null) return ["The stop was not found on this route."];
            stop.Latitude = Round(latitude);
            stop.Longitude = Round(longitude);
            return [];
        });

    public Task<IReadOnlyList<string>> MoveStopAsync(int routeId, int stopId, bool earlier) => EditAsync(routeId, async db =>
    {
        var stops = await db.RouteStops.Where(stop => stop.RouteId == routeId).OrderBy(stop => stop.StopOrder).ToListAsync();
        var index = stops.FindIndex(stop => stop.Id == stopId);
        if (index < 0) return ["The stop was not found on this route."];
        var otherIndex = earlier ? index - 1 : index + 1;
        if (otherIndex < 0 || otherIndex >= stops.Count) return [earlier ? "The stop is already first." : "The stop is already last."];

        // Positions are unique within a route, so swap through a free position.
        var stop = stops[index];
        var neighbor = stops[otherIndex];
        var used = stops.Select(item => item.StopOrder).ToHashSet();
        var spare = Enumerable.Range(1, stops.Count + 1).First(position => !used.Contains(position));
        var (position, neighborPosition) = (stop.StopOrder, neighbor.StopOrder);
        stop.StopOrder = spare;
        await db.SaveChangesAsync();
        neighbor.StopOrder = position;
        await db.SaveChangesAsync();
        stop.StopOrder = neighborPosition;
        return [];
    });

    public Task<IReadOnlyList<string>> DeleteStopAsync(int routeId, int stopId) => EditAsync(routeId, async db =>
    {
        var deleted = await db.RouteStops.Where(stop => stop.RouteId == routeId && stop.Id == stopId).ExecuteDeleteAsync();
        return deleted == 0 ? ["The stop was not found on this route."] : [];
    });

    /// <summary>Plans the route again, for example after the road service was unavailable.</summary>
    public Task<IReadOnlyList<string>> RecalculateAsync(int routeId) => EditAsync(routeId, _ => Task.FromResult<IReadOnlyList<string>>([]));

    /// <summary>The OSRM server a browser may ask when this server cannot reach it, or null when road routing is off.</summary>
    public string? RoadServiceUrl => string.IsNullOrWhiteSpace(routingOptions.Value.OsrmUrl) ? null : routingOptions.Value.OsrmUrl.TrimEnd('/');

    /// <summary>The points a road plan for this map must follow: every stop in order, then campus. Null until all are placed.</summary>
    public static IReadOnlyList<GeoPoint>? RoadPoints(RouteMapData map) =>
        map.Stops.Count == 0 || map.Stops.Any(stop => !stop.IsPlaced) ? null
            : [.. map.Stops.Select(stop => new GeoPoint(stop.Latitude!.Value, stop.Longitude!.Value)), new(map.Campus.Latitude, map.Campus.Longitude)];

    /// <summary>
    /// Saves a road plan that the editor's browser fetched from OSRM after this server could not. The response is checked
    /// before use, and it is accepted only while the route's stops are still the points it was planned for.
    /// </summary>
    public async Task<IReadOnlyList<string>> UseBrowserRoadPlanAsync(int routeId, IReadOnlyList<GeoPoint> points, string response)
    {
        const string unusable = "The road route could not be used, so times stay estimated from distance.";
        RoutePlan plan;
        try
        {
            if (response.Length > 32_000) return [unusable];
            using var json = JsonDocument.Parse(response, new JsonDocumentOptions { MaxDepth = 8 });
            plan = Osrm.Parse(json.RootElement, points.Count, routingOptions.Value.BusTimeFactor);
        }
        catch (Exception exception) when (Osrm.IsBadResponse(exception))
        {
            return [unusable];
        }

        if (!Osrm.IsPlausible(points, plan, CampusPoint, Campus.ServiceRadiusKm)) return [unusable];
        return await EditAsync(routeId, async db =>
        {
            var stops = await db.RouteStops.AsNoTracking().Where(stop => stop.RouteId == routeId).OrderBy(stop => stop.StopOrder)
                .Select(stop => new { stop.Latitude, stop.Longitude }).ToListAsync();
            var current = stops.All(stop => stop.Latitude != null && stop.Longitude != null)
                ? stops.Select(stop => new GeoPoint(stop.Latitude!.Value, stop.Longitude!.Value)).Append(CampusPoint).ToArray()
                : [];
            return current.SequenceEqual(points) ? [] : (IReadOnlyList<string>)["The stops changed while the road route was loading. Try again."];
        }, plan);
    }

    public async Task<StudentRouteData?> GetStudentAsync()
    {
        var userId = await access.RequireRoleAsync(PortalRoles.Student);
        await using var db = await contexts.CreateDbContextAsync();
        var student = await db.Students.AsNoTracking().Where(record => record.UserId == userId)
            .Select(record => new { record.RouteId, record.HomeLatitude, record.HomeLongitude, record.StopId }).SingleOrDefaultAsync();
        if (student is null) return null;
        var map = await ReadAsync(db, student.RouteId, canEdit: false);
        if (map is null) return null;

        var home = student.HomeLatitude is double latitude ? new MapPoint(latitude, student.HomeLongitude!.Value) : null;
        var stop = map.Stops.FirstOrDefault(record => record.Id == student.StopId);
        int? walk = home is not null && stop is { Latitude: double stopLatitude, Longitude: double stopLongitude }
            ? (int)Math.Round(Geo.DistanceMeters(new(home.Latitude, home.Longitude), new(stopLatitude, stopLongitude)))
            : null;
        return new(map, home, stop, walk);
    }

    public async Task<HomeResult> SetHomeAsync(double latitude, double longitude)
    {
        var userId = await access.RequireRoleAsync(PortalRoles.Student);
        var errors = ValidatePoint(latitude, longitude);
        if (errors.Count > 0) return new(errors, null);

        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var student = await db.Students.SingleOrDefaultAsync(record => record.UserId == userId) ?? throw new UnauthorizedAccessException();
        student.HomeLatitude = Round(latitude);
        student.HomeLongitude = Round(longitude);
        var home = new GeoPoint(student.HomeLatitude.Value, student.HomeLongitude.Value);
        var nearest = Nearest(await LocatedStopsAsync(db), home);
        if (nearest is not null)
        {
            var walk = Walk(Geo.DistanceMeters(home, nearest.Point));
            if (nearest.Id != student.StopId)
            {
                await NotificationService.QueueAsync(db, [userId], NotificationKinds.Route, "Stop assigned",
                    $"{nearest.Name} on {nearest.Route} is your nearest stop, about {walk} from home.", "/student/route");
            }

            student.StopId = nearest.Id;
            student.RouteId = nearest.RouteId;
        }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return nearest is null
            ? new([], "Your home was saved. No stops are on the map yet, so your stop will be assigned when the transport team adds them.")
            : new([], $"Your home was saved. Your nearest stop is {nearest.Name} on {nearest.Route}.");
    }

    public async Task ClearHomeAsync()
    {
        var userId = await access.RequireRoleAsync(PortalRoles.Student);
        await using var db = await contexts.CreateDbContextAsync();
        await db.Students.Where(record => record.UserId == userId).ExecuteUpdateAsync(update => update
            .SetProperty(record => record.HomeLatitude, (double?)null)
            .SetProperty(record => record.HomeLongitude, (double?)null)
            .SetProperty(record => record.StopId, (int?)null));
    }

    /// <summary>The nearest placed stop on the given route, used when an administrator moves a student to another route.</summary>
    internal static async Task<int?> NearestStopOnRouteAsync(ApplicationDbContext db, int routeId, double? latitude, double? longitude)
    {
        if (latitude is not double lat || longitude is not double lng) return null;
        var stops = await db.RouteStops.Where(stop => stop.RouteId == routeId && stop.Latitude != null)
            .Select(stop => new { stop.Id, Latitude = stop.Latitude!.Value, Longitude = stop.Longitude!.Value }).ToListAsync();
        return stops.OrderBy(stop => Geo.DistanceMeters(new(lat, lng), new(stop.Latitude, stop.Longitude)))
            .Select(stop => (int?)stop.Id).FirstOrDefault();
    }

    /// <summary>A walking distance to the nearest 10 m, or to 0.1 km from 1 km up.</summary>
    public static string Walk(double meters)
    {
        var rounded = Math.Max(10, Math.Round(meters / 10) * 10);
        return rounded < 1000 ? $"{rounded:0} m" : $"{meters / 1000:0.0} km";
    }

    private async Task<IReadOnlyList<string>> EditAsync(int routeId, Func<ApplicationDbContext, Task<IReadOnlyList<string>>> change,
        RoutePlan? plan = null)
    {
        var (userId, role) = await access.RequireAnyRoleAsync(PortalRoles.Admin, PortalRoles.Driver);
        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await TransportLocks.RouteAsync(db, routeId);
        if (role == PortalRoles.Driver && !await DrivesAsync(db, userId, routeId)) throw new UnauthorizedAccessException();
        if (!await db.Routes.AnyAsync(route => route.Id == routeId)) return ["The route was not found."];

        var errors = await change(db);
        if (errors.Count > 0) return errors;
        await db.SaveChangesAsync();
        await RefreshAsync(db, routeId, plan);
        await transaction.CommitAsync();
        return [];
    }

    /// <summary>
    /// Plans the morning direction through every placed stop to campus, or uses a checked plan the caller supplies, then
    /// updates schedule arrivals and reassigns students.
    /// </summary>
    private async Task RefreshAsync(ApplicationDbContext db, int routeId, RoutePlan? supplied = null)
    {
        var route = await db.Routes.SingleAsync(record => record.Id == routeId);
        var stops = await db.RouteStops.Where(stop => stop.RouteId == routeId).OrderBy(stop => stop.StopOrder).ToListAsync();
        if (stops.Count == 0 || stops.Any(stop => stop.Latitude is null || stop.Longitude is null))
        {
            route.PathJson = null;
            route.LegSeconds = null;
            route.LegMeters = null;
            route.TimingSource = null;
            route.TimingUpdatedAt = null;
        }
        else
        {
            var points = stops.Select(stop => new GeoPoint(stop.Latitude!.Value, stop.Longitude!.Value)).Append(CampusPoint).ToArray();
            var plan = supplied ?? await directions.PlanAsync(points);
            route.PathJson = JsonSerializer.Serialize(plan.Path);
            route.LegSeconds = [.. plan.LegSeconds];
            route.LegMeters = [.. plan.LegMeters];
            route.TimingSource = plan.Source;
            route.TimingUpdatedAt = DateTimeOffset.UtcNow;
            foreach (var schedule in await db.Schedules.Where(schedule => schedule.RouteId == routeId).ToListAsync())
            {
                var arrival = RouteTimetable.Build(schedule.DepartureTime, schedule.Direction, route.LegSeconds, DwellSeconds).Arrival;
                if (arrival != schedule.DepartureTime) schedule.ExpectedArrivalTime = arrival;
            }
        }

        await db.SaveChangesAsync();
        await ReassignStudentsAsync(db, routeId);
    }

    /// <summary>
    /// Gives each student on the edited route with a home pin the nearest placed stop. Students on other routes keep
    /// their assignment until they move their own pin, so editing one route never pulls riders off another.
    /// </summary>
    private static async Task ReassignStudentsAsync(ApplicationDbContext db, int routeId)
    {
        var candidates = await LocatedStopsAsync(db);
        // A consistent order keeps concurrent route edits from locking student rows in opposite orders.
        var students = await db.Students.Where(student => student.RouteId == routeId && student.HomeLatitude != null && student.User.IsActive)
            .OrderBy(student => student.Id).ToListAsync();
        foreach (var student in students)
        {
            var home = new GeoPoint(student.HomeLatitude!.Value, student.HomeLongitude!.Value);
            var nearest = Nearest(candidates, home);
            if (nearest is null || nearest.Id == student.StopId) continue;
            student.StopId = nearest.Id;
            student.RouteId = nearest.RouteId;
            await NotificationService.QueueAsync(db, [student.UserId], NotificationKinds.Route, "Your stop changed",
                $"Your nearest stop is now {nearest.Name} on {nearest.Route}, about {Walk(Geo.DistanceMeters(home, nearest.Point))} from home.",
                "/student/route");
        }

        await db.SaveChangesAsync();
    }

    private static Task<List<StopCandidate>> LocatedStopsAsync(ApplicationDbContext db) =>
        db.RouteStops.AsNoTracking().Where(stop => stop.Latitude != null && stop.Longitude != null && stop.Route.IsActive)
            .OrderBy(stop => stop.Id)
            .Select(stop => new StopCandidate(stop.Id, stop.RouteId, stop.StopName, stop.Route.RouteName,
                new GeoPoint(stop.Latitude!.Value, stop.Longitude!.Value)))
            .ToListAsync();

    private static StopCandidate? Nearest(IEnumerable<StopCandidate> stops, GeoPoint home) =>
        stops.MinBy(stop => Geo.DistanceMeters(home, stop.Point));

    private async Task<RouteMapData?> ReadAsync(ApplicationDbContext db, int routeId, bool canEdit)
    {
        var route = await db.Routes.AsNoTracking().Where(record => record.Id == routeId)
            .Select(record => new
            {
                record.Id, record.RouteName, record.IsActive, record.PathJson, record.LegSeconds, record.LegMeters,
                record.TimingSource, record.TimingUpdatedAt
            }).SingleOrDefaultAsync();
        if (route is null) return null;
        var stops = await db.RouteStops.AsNoTracking().Where(stop => stop.RouteId == routeId).OrderBy(stop => stop.StopOrder)
            .Select(stop => new { stop.Id, stop.StopName, stop.LocationDescription, stop.Latitude, stop.Longitude }).ToListAsync();
        var schedules = await db.Schedules.AsNoTracking().Where(schedule => schedule.RouteId == routeId && schedule.IsActive)
            .OrderBy(schedule => schedule.Direction).ThenBy(schedule => schedule.DepartureTime)
            .Select(schedule => new { schedule.Id, schedule.Direction, schedule.OperatingDays, schedule.DepartureTime, schedule.ExpectedArrivalTime })
            .ToListAsync();

        // Cached timing only counts while it still matches the stops.
        var legs = route.LegSeconds is { } seconds && seconds.Length == stops.Count && stops.Count > 0 ? seconds : null;
        var timetables = schedules.Select(schedule =>
        {
            if (legs is null)
            {
                return new RouteSchedule(schedule.Id, schedule.Direction, schedule.OperatingDays, schedule.DepartureTime,
                    schedule.ExpectedArrivalTime, []);
            }

            var times = RouteTimetable.Build(schedule.DepartureTime, schedule.Direction, legs, DwellSeconds);
            return new RouteSchedule(schedule.Id, schedule.Direction, schedule.OperatingDays, schedule.DepartureTime, times.Arrival, times.Stops);
        }).ToList();
        var morning = timetables.FirstOrDefault(schedule => schedule.Direction == TripDirection.ToCampus && schedule.StopTimes.Count > 0);
        var mapStops = stops.Select((stop, index) => new MapStop(stop.Id, index + 1, stop.StopName, stop.LocationDescription,
            stop.Latitude, stop.Longitude, morning?.StopTimes[index])).ToList();
        return new(route.Id, route.RouteName, route.IsActive, Campus.Name, new(Campus.Latitude, Campus.Longitude), mapStops,
            legs is null ? null : route.PathJson, legs, legs is null ? null : route.LegMeters, legs is null ? null : route.TimingSource,
            route.TimingUpdatedAt, timetables, canEdit, DwellSeconds);
    }

    private static Task<bool> DrivesAsync(ApplicationDbContext db, string userId, int routeId) =>
        db.Drivers.AnyAsync(driver => driver.UserId == userId && driver.IsActive && driver.RouteId == routeId);

    private IReadOnlyList<string> Validate(StopDraft draft, bool requirePoint)
    {
        var errors = InputValidation.GetErrors(draft);
        if (errors.Count > 0) return errors;
        if (draft.Latitude is null != draft.Longitude is null) return ["Place the stop on the map."];
        if (draft.Latitude is not double latitude) return requirePoint ? ["Place the stop on the map."] : [];
        return ValidatePoint(latitude, draft.Longitude!.Value);
    }

    private IReadOnlyList<string> ValidatePoint(double latitude, double longitude)
    {
        if (!Geo.IsValid(latitude, longitude)) return ["Choose a point on the map."];
        return Geo.DistanceMeters(new(latitude, longitude), CampusPoint) > Campus.ServiceRadiusKm * 1000
            ? [$"Choose a point within {Campus.ServiceRadiusKm:0} km of {Campus.Name}."]
            : [];
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    private static double? Round(double? value) => value is double number ? Math.Round(number, 6) : null;
    private static double Round(double value) => Math.Round(value, 6);

    private sealed record StopCandidate(int Id, int RouteId, string Name, string Route, GeoPoint Point);
}

public sealed class StopDraft
{
    public int Id { get; init; }
    [Required(ErrorMessage = "Enter a stop name."), StringLength(120)] public string Name { get; set; } = "";
    [StringLength(250)] public string? Location { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
}

public sealed record MapPoint(double Latitude, double Longitude);

/// <summary>A stop in route order; Time is the arrival on the first morning run when the route is planned.</summary>
public sealed record MapStop(int Id, int Position, string Name, string? Location, double? Latitude, double? Longitude, TimeOnly? Time)
{
    public bool IsPlaced => Latitude is not null && Longitude is not null;
}

/// <summary>An active schedule; StopTimes follow route order and are empty until every stop is on the map.</summary>
public sealed record RouteSchedule(int Id, TripDirection Direction, OperatingDays Days, TimeOnly Departure, TimeOnly Arrival,
    IReadOnlyList<TimeOnly> StopTimes);

public sealed record RouteMapData(int RouteId, string Name, bool IsActive, string CampusName, MapPoint Campus,
    IReadOnlyList<MapStop> Stops, string? PathJson, IReadOnlyList<int>? LegSeconds, IReadOnlyList<int>? LegMeters, string? TimingSource,
    DateTimeOffset? TimingUpdatedAt, IReadOnlyList<RouteSchedule> Schedules, bool CanEdit, int DwellSeconds)
{
    public bool IsPlanned => LegSeconds is not null;
    public double TotalKilometres => (LegMeters?.Sum() ?? 0) / 1000.0;

    /// <summary>Minutes from the first stop to campus, including stops along the way.</summary>
    public int TotalMinutes => LegSeconds is null ? 0
        : (int)Math.Round((LegSeconds.Sum() + DwellSeconds * Math.Max(0, LegSeconds.Count - 1)) / 60.0);
}

public sealed record StudentRouteData(RouteMapData Map, MapPoint? Home, MapStop? Stop, int? WalkMeters);
public sealed record HomeResult(IReadOnlyList<string> Errors, string? Notice);
