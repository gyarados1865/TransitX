using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TransitX.Authorization;
using TransitX.Models;
using TransitX.Services;
using TransitX.ViewModels;
using Xunit;

namespace TransitX.Tests;

[Collection("Portal workflow tests")]
public sealed class TripTests(WebApplicationFactory<Program> application) : IClassFixture<WebApplicationFactory<Program>>
{
    private const OperatingDays Weekdays = OperatingDays.Monday | OperatingDays.Tuesday | OperatingDays.Wednesday |
        OperatingDays.Thursday | OperatingDays.Friday;

    [DatabaseFact]
    public async Task DriversRequestSchedulesAndTripsThatTheOfficeDecides()
    {
        await using var session = await AdminTestSession.CreateAsync(application.Services);
        var clock = application.Services.GetRequiredService<TransportClock>();
        var routing = application.Services.GetRequiredService<IOptions<RoutingOptions>>();
        var provisioning = new AccountProvisioning(session.Access, session.Scopes);
        var officeSchedules = new ScheduleManagement(session.Access, session.Contexts, routing);
        var officeTrips = new TripManagement(session.Access, session.Contexts, clock);
        var db = session.Database;
        var token = Guid.NewGuid().ToString("N");
        var route = Route($"Trip test route {token}");
        var otherRoute = Route($"Other trip route {token}");
        var firstBus = new Bus { RegistrationNumber = $"A-{token}", Model = "Trip test bus", Capacity = 40 };
        var otherBus = new Bus { RegistrationNumber = $"B-{token}", Model = "Trip test bus", Capacity = 40 };
        db.AddRange(route, otherRoute, firstBus, otherBus);
        await db.SaveChangesAsync();
        var firstEmail = $"trip-a-{token}@example.test";
        var otherEmail = $"trip-b-{token}@example.test";
        var today = DateOnly.FromDateTime(clock.Now.DateTime);

        try
        {
            foreach (var (email, license) in new[] { (firstEmail, $"A-{token}"), (otherEmail, $"B-{token}") })
            {
                Assert.Empty(await provisioning.CreateAsync(new AccountInput
                {
                    Role = PortalRoles.Driver, FullName = "Trip test driver", Email = email,
                    Password = $"Test!{Guid.NewGuid():N}9a", LicenseNumber = license
                }));
            }

            var first = await db.Drivers.AsNoTracking().Include(driver => driver.User).SingleAsync(driver => driver.User.Email == firstEmail);
            var other = await db.Drivers.AsNoTracking().Include(driver => driver.User).SingleAsync(driver => driver.User.Email == otherEmail);
            var firstAccess = await session.AccessForAsync(first.User);
            var otherAccess = await session.AccessForAsync(other.User);
            var schedules = new ScheduleManagement(firstAccess, session.Contexts, routing);
            var otherSchedules = new ScheduleManagement(otherAccess, session.Contexts, routing);
            var trips = new TripManagement(firstAccess, session.Contexts, clock);
            var otherTrips = new TripManagement(otherAccess, session.Contexts, clock);

            // Without a route there is nothing to schedule, and the office cannot request schedules or trips itself.
            Assert.Null((await schedules.ListMineAsync()).RouteId);
            Assert.Contains("route", Assert.Single(await schedules.RequestAsync(Schedule(TripDirection.ToCampus, new(7, 0), Weekdays))));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => officeSchedules.RequestAsync(Schedule(TripDirection.ToCampus, new(7, 0), Weekdays)));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => officeTrips.RequestAsync(new TripRequest { ScheduleId = 1, From = today }));
            await db.Drivers.Where(driver => driver.Id == first.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(driver => driver.RouteId, route.Id).SetProperty(driver => driver.BusId, firstBus.Id));
            await db.Drivers.Where(driver => driver.Id == other.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(driver => driver.RouteId, otherRoute.Id).SetProperty(driver => driver.BusId, otherBus.Id));

            // Schedules: arrival from the route plan, no empty days, no duplicate departures.
            Assert.True((await schedules.ListMineAsync()).CanRequest);
            Assert.Contains("day", Assert.Single(await schedules.RequestAsync(Schedule(TripDirection.ToCampus, new(7, 0), OperatingDays.None))));
            Assert.Empty(await schedules.RequestAsync(Schedule(TripDirection.ToCampus, new(7, 0), Weekdays)));
            Assert.Contains("already", Assert.Single(await schedules.RequestAsync(Schedule(TripDirection.ToCampus, new(7, 0), OperatingDays.Monday))));
            Assert.Empty(await schedules.RequestAsync(Schedule(TripDirection.FromCampus, new(16, 0), Weekdays | OperatingDays.Saturday)));
            var mine = await schedules.ListMineAsync();
            Assert.All(mine.Schedules, schedule => Assert.Equal((ApprovalStatus.Pending, false), (schedule.Approval, schedule.IsActive)));
            var morning = Assert.Single(mine.Schedules, schedule => schedule.Direction == TripDirection.ToCampus);
            var evening = Assert.Single(mine.Schedules, schedule => schedule.Direction == TripDirection.FromCampus);
            Assert.Equal(RouteTimetable.Build(new(7, 0), TripDirection.ToCampus, route.LegSeconds!, routing.Value.DwellSeconds).Arrival, morning.Arrival);
            Assert.Empty((await otherSchedules.ListMineAsync()).Schedules);
            var officeUser = session.Principal.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value;
            Assert.Equal(1, await db.Notifications.CountAsync(notice => notice.Title == "Schedule waiting for approval" &&
                notice.Body.Contains(token) && notice.Body.Contains("evening") && notice.UserId == officeUser));

            // The counts beside the admin menu include the requests, and only administrators get them.
            var queue = new ReviewQueue(session.Contexts, application.Services.GetRequiredService<IOptions<Microsoft.AspNetCore.Identity.IdentityOptions>>());
            Assert.True((await queue.GetAsync(session.Principal))!.Schedules >= 2);
            Assert.Null(await queue.GetAsync(await session.PrincipalForAsync(first.User)));

            // The office decides; drivers cannot.
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => schedules.ApproveAsync(morning.Id));
            var waiting = await officeSchedules.ListAsync(route.Id, ApprovalStatus.Pending, 1);
            Assert.Equal(2, waiting.Items.Count);
            Assert.All(waiting.Items, row => Assert.Equal("Trip test driver", row.Driver));
            Assert.Empty(await officeSchedules.ApproveAsync(morning.Id));
            Assert.NotEmpty(await officeSchedules.ApproveAsync(morning.Id));
            Assert.Empty(await officeSchedules.DisapproveAsync(evening.Id, "  Too late for the guards.  "));
            Assert.Equal("Schedule not approved", await LatestTitleAsync(first.UserId));
            mine = await schedules.ListMineAsync();
            Assert.Equal((ApprovalStatus.Approved, true), (mine.Schedules.Single(row => row.Id == morning.Id).Approval, mine.Schedules.Single(row => row.Id == morning.Id).IsActive));
            Assert.Equal("Too late for the guards.", mine.Schedules.Single(row => row.Id == evening.Id).ReviewNote);

            // Approved schedules stay as they are; one that was turned down can change and go back, or be withdrawn.
            Assert.NotEmpty(await schedules.RequestAsync(Schedule(TripDirection.ToCampus, new(7, 30), Weekdays, morning.Id)));
            Assert.NotEmpty(await schedules.WithdrawAsync(morning.Id));
            Assert.NotEmpty(await otherSchedules.WithdrawAsync(evening.Id));
            Assert.Empty(await schedules.RequestAsync(Schedule(TripDirection.FromCampus, new(15, 30), Weekdays, evening.Id)));
            var resent = (await schedules.ListMineAsync()).Schedules.Single(row => row.Id == evening.Id);
            Assert.Equal((ApprovalStatus.Pending, new TimeOnly(15, 30), (string?)null), (resent.Approval, resent.Departure, resent.ReviewNote));
            Assert.Empty(await schedules.WithdrawAsync(evening.Id));
            Assert.Single((await schedules.ListMineAsync()).Schedules);

            // Trip requests use the driver's own approved schedules and bus, on the schedule's days only.
            var options = await trips.GetDriverOptionsAsync();
            Assert.Equal((true, $"A-{token}"), (options.CanRequest, options.Bus));
            Assert.Equal(morning.Id, Assert.Single(options.Schedules).Id);
            Assert.Empty((await otherTrips.GetDriverOptionsAsync()).Schedules);
            var from = today.AddDays(7);
            Assert.NotEmpty((await otherTrips.RequestAsync(new TripRequest { ScheduleId = morning.Id, From = from })).Errors);
            Assert.NotEmpty((await trips.RequestAsync(new TripRequest { ScheduleId = morning.Id, From = today.AddDays(-1) })).Errors);
            Assert.NotEmpty((await trips.RequestAsync(new TripRequest { ScheduleId = morning.Id, From = from, To = from.AddDays(-1) })).Errors);
            Assert.NotEmpty((await trips.RequestAsync(new TripRequest { ScheduleId = morning.Id, From = from, To = from.AddDays(TripManagement.MaxDaysPerRequest) })).Errors);
            var week = await trips.RequestAsync(new TripRequest { ScheduleId = morning.Id, From = from, To = from.AddDays(6) });
            Assert.Equal((5, 0), (week.Created, week.Skipped.Count));
            var again = await trips.RequestAsync(new TripRequest { ScheduleId = morning.Id, From = from, To = from.AddDays(6) });
            Assert.Equal((0, 5), (again.Created, again.Skipped.Count));
            Assert.Contains("already", Assert.Single(again.Errors));

            var requested = (await trips.ListForDriverAsync(null, 1)).Items.OrderBy(trip => trip.Date).ToList();
            Assert.Equal(5, requested.Count);
            Assert.All(requested, trip => Assert.Equal((ApprovalStatus.Pending, firstBus.Id, morning.Arrival), (trip.Approval, trip.BusId, trip.End)));
            Assert.All(requested, trip => Assert.NotEqual(DayOfWeek.Saturday, trip.Date.DayOfWeek));
            Assert.Empty((await otherTrips.ListForDriverAsync(null, 1)).Items);
            Assert.NotEmpty(await trips.StartAsync(requested[0].Id));

            // The office approves, disapproves and deletes; only approved trips run, and only their own driver runs them.
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => trips.ApproveAsync(requested[0].Id));
            Assert.Equal(5, (await officeTrips.ListForAdminAsync(token, null, ApprovalStatus.Pending, 1)).Items.Count);
            Assert.Empty(await officeTrips.ApproveAsync(requested[0].Id));
            Assert.Equal("Trip approved", await LatestTitleAsync(first.UserId));
            Assert.Empty(await officeTrips.ApproveAsync(requested[1].Id));
            Assert.Empty(await officeTrips.DisapproveAsync(requested[2].Id, null));
            Assert.NotEmpty(await trips.CancelAsync(requested[2].Id));
            Assert.Equal(1, (await trips.RequestAsync(new TripRequest { ScheduleId = morning.Id, From = requested[2].Date })).Created);
            Assert.Empty(await trips.WithdrawAsync(requested[2].Id));
            Assert.Empty(await trips.WithdrawAsync(requested[3].Id));
            Assert.NotEmpty(await trips.WithdrawAsync(requested[0].Id));
            Assert.NotEmpty(await otherTrips.StartAsync(requested[0].Id));
            Assert.Empty(await trips.StartAsync(requested[0].Id));
            Assert.NotEmpty(await trips.StartAsync(requested[1].Id));
            Assert.NotEmpty(await officeTrips.DeleteAsync(requested[0].Id));
            Assert.NotEmpty(await officeTrips.DisapproveAsync(requested[0].Id, null));
            Assert.Empty(await trips.CompleteAsync(requested[0].Id));
            Assert.Empty(await trips.CancelAsync(requested[1].Id));
            Assert.NotEmpty(await trips.StartAsync(requested[1].Id));
            Assert.Empty(await officeTrips.DeleteAsync(requested[4].Id));
            Assert.Equal("Trip removed", await LatestTitleAsync(first.UserId));
            Assert.Contains("Trips use", Assert.Single(await officeSchedules.DeleteAsync(morning.Id)));

            // Two requests for the same run at once: one trip is created and the other request reports the clash.
            var day = from.AddDays(14);
            while (!Weekdays.HasFlag(TripManagement.DayOf(day))) day = day.AddDays(1);
            var raced = await Task.WhenAll(
                trips.RequestAsync(new TripRequest { ScheduleId = morning.Id, From = day }),
                trips.RequestAsync(new TripRequest { ScheduleId = morning.Id, From = day }));
            Assert.Single(raced, result => result.Created == 1);
            Assert.Single(raced, result => result.Created == 0 && result.Errors.Count == 1);
        }
        finally
        {
            await db.Trips.Where(trip => trip.RouteId == route.Id || trip.RouteId == otherRoute.Id).ExecuteDeleteAsync();
            foreach (var email in new[] { firstEmail, otherEmail })
            {
                var user = await session.Users.FindByEmailAsync(email);
                if (user is null) continue;
                await db.Drivers.Where(driver => driver.UserId == user.Id).ExecuteDeleteAsync();
                Assert.True((await session.Users.DeleteAsync(user)).Succeeded);
            }

            await db.Notifications.Where(notice => notice.Body.Contains(token)).ExecuteDeleteAsync();
            await db.Schedules.Where(schedule => schedule.RouteId == route.Id || schedule.RouteId == otherRoute.Id).ExecuteDeleteAsync();
            await db.RouteStops.Where(stop => stop.RouteId == route.Id || stop.RouteId == otherRoute.Id).ExecuteDeleteAsync();
            await db.Routes.Where(record => record.Id == route.Id || record.Id == otherRoute.Id).ExecuteDeleteAsync();
            await db.Buses.Where(bus => bus.Id == firstBus.Id || bus.Id == otherBus.Id).ExecuteDeleteAsync();
        }

        async Task<string> LatestTitleAsync(string userId) => await db.Notifications.Where(notice => notice.UserId == userId)
            .OrderByDescending(notice => notice.Id).Select(notice => notice.Title).FirstAsync();
    }

    /// <summary>An approved route with two stops and a current plan, as a driver's route is once the office approves it.</summary>
    private static TransportRoute Route(string name) => new()
    {
        RouteName = name, StartPoint = "Faizabad", EndPoint = "Air University", Approval = ApprovalStatus.Approved, IsActive = true,
        LegSeconds = [600, 900], LegMeters = [5_000, 7_000],
        Stops =
        {
            new RouteStop { StopName = "First stop", StopOrder = 1, Latitude = 33.66, Longitude = 73.08 },
            new RouteStop { StopName = "Second stop", StopOrder = 2, Latitude = 33.69, Longitude = 73.05 }
        }
    };

    private static ScheduleInput Schedule(TripDirection direction, TimeOnly departure, OperatingDays days, int id = 0) =>
        new() { Id = id, Direction = direction, Departure = departure, Days = days };
}
