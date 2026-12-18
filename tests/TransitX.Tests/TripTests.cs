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
    public async Task TheOfficeAssignsSchedulesAtUniversityHoursAndTripsThatDriversRun()
    {
        await using var session = await AdminTestSession.CreateAsync(application.Services);
        var clock = application.Services.GetRequiredService<TransportClock>();
        var routing = application.Services.GetRequiredService<IOptions<RoutingOptions>>();
        var campus = application.Services.GetRequiredService<IOptions<CampusOptions>>();
        var provisioning = new AccountProvisioning(session.Access, session.Scopes);
        var officeSchedules = new ScheduleManagement(session.Access, session.Contexts, routing, campus);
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
        var from = today.AddDays(7);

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
            var schedules = new ScheduleManagement(firstAccess, session.Contexts, routing, campus);
            var otherSchedules = new ScheduleManagement(otherAccess, session.Contexts, routing, campus);
            var trips = new TripManagement(firstAccess, session.Contexts, clock);
            var otherTrips = new TripManagement(otherAccess, session.Contexts, clock);

            // Drivers only see schedules and trips: they cannot add, assign or decide them.
            Assert.Null((await schedules.ListMineAsync()).RouteId);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => schedules.AddAsync(Schedule(route.Id, TripDirection.ToCampus, Weekdays)));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => trips.AssignAsync(new TripRequest { RouteId = route.Id, From = from }));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => trips.GetAssignOptionsAsync());
            Assert.Contains("driver", Assert.Single((await officeTrips.AssignAsync(new TripRequest { RouteId = route.Id, From = from })).Errors));
            await db.Drivers.Where(driver => driver.Id == first.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(driver => driver.RouteId, route.Id).SetProperty(driver => driver.BusId, firstBus.Id));
            await db.Drivers.Where(driver => driver.Id == other.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(driver => driver.RouteId, otherRoute.Id).SetProperty(driver => driver.BusId, otherBus.Id));
            Assert.Contains("schedule", Assert.Single((await officeTrips.AssignAsync(new TripRequest { RouteId = route.Id, From = from })).Errors));

            // Schedules follow the university's hours: 26 minutes of travel and waiting means leaving at 8:34 AM to arrive at
            // 9:00 AM, and the evening run leaves at 4:00 PM. One run per direction a day, and at least one day.
            Assert.Contains("day", Assert.Single(await officeSchedules.AddAsync(Schedule(route.Id, TripDirection.ToCampus, OperatingDays.None))));
            Assert.Contains("route", Assert.Single(await officeSchedules.AddAsync(Schedule(0, TripDirection.ToCampus, Weekdays))));
            Assert.Empty(await officeSchedules.AddAsync(Schedule(route.Id, TripDirection.ToCampus, Weekdays)));
            Assert.Equal("Schedule assigned", await LatestTitleAsync(first.UserId));
            Assert.Contains("already", Assert.Single(await officeSchedules.AddAsync(Schedule(route.Id, TripDirection.ToCampus, OperatingDays.Monday))));
            Assert.Empty(await officeSchedules.AddAsync(Schedule(route.Id, TripDirection.FromCampus, Weekdays | OperatingDays.Saturday)));
            var mine = await schedules.ListMineAsync();
            Assert.True(mine.RouteInService);
            var morning = Assert.Single(mine.Schedules, schedule => schedule.Direction == TripDirection.ToCampus);
            var evening = Assert.Single(mine.Schedules, schedule => schedule.Direction == TripDirection.FromCampus);
            Assert.Equal((new TimeOnly(8, 34), new TimeOnly(9, 0)), (morning.Departure, morning.Arrival));
            Assert.Equal((new TimeOnly(16, 0), new TimeOnly(16, 26)), (evening.Departure, evening.Arrival));
            Assert.All(mine.Schedules, schedule => Assert.Equal((ApprovalStatus.Approved, true), (schedule.Approval, schedule.IsActive)));
            Assert.Equal("morning run at 8:34 AM, Mon–Fri", ScheduleManagement.Describe(morning.Direction, morning.Departure, morning.Days));
            Assert.Empty((await otherSchedules.ListMineAsync()).Schedules);

            // The office takes a schedule out of service and puts it back; drivers cannot.
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => schedules.DisapproveAsync(evening.Id, null));
            Assert.Empty(await officeSchedules.DisapproveAsync(evening.Id, null));
            Assert.Equal("Schedule out of service", await LatestTitleAsync(first.UserId));
            Assert.Single((await schedules.ListMineAsync()).Schedules);
            Assert.Empty(await officeSchedules.ApproveAsync(evening.Id));
            Assert.NotEmpty(await officeSchedules.ApproveAsync(evening.Id));
            Assert.Equal(2, (await schedules.ListMineAsync()).Schedules.Count);

            // Trips go to the route's driver and bus, on the schedules' days only, in service at once.
            var option = Assert.Single((await officeTrips.GetAssignOptionsAsync()).Routes, choice => choice.Id == route.Id);
            Assert.Equal(("Trip test driver", $"A-{token}", 2), (option.Driver, option.Bus, option.Schedules.Count));
            Assert.NotEmpty((await officeTrips.AssignAsync(new TripRequest { RouteId = route.Id, From = today.AddDays(-1) })).Errors);
            Assert.NotEmpty((await officeTrips.AssignAsync(new TripRequest { RouteId = route.Id, From = from, To = from.AddDays(-1) })).Errors);
            Assert.NotEmpty((await officeTrips.AssignAsync(new TripRequest { RouteId = route.Id, From = from, To = from.AddDays(TripManagement.MaxDaysPerRequest) })).Errors);
            var week = await officeTrips.AssignAsync(new TripRequest { RouteId = route.Id, Runs = TripRuns.Morning, From = from, To = from.AddDays(6) });
            Assert.Equal((5, 0), (week.Created, week.Skipped.Count));
            Assert.Equal("Trips assigned", await LatestTitleAsync(first.UserId));
            var again = await officeTrips.AssignAsync(new TripRequest { RouteId = route.Id, Runs = TripRuns.Morning, From = from, To = from.AddDays(6) });
            Assert.Equal((0, 5), (again.Created, again.Skipped.Count));
            Assert.Contains("already", Assert.Single(again.Errors));
            // Both runs: the mornings already exist, so only the six evenings (Monday to Saturday) are added.
            var both = await officeTrips.AssignAsync(new TripRequest { RouteId = route.Id, From = from, To = from.AddDays(6) });
            Assert.Equal((6, 5), (both.Created, both.Skipped.Count));

            var assigned = await db.Trips.AsNoTracking().Where(trip => trip.ScheduleId == morning.Id).OrderBy(trip => trip.TripDate).ToListAsync();
            Assert.Equal(5, assigned.Count);
            Assert.All(assigned, trip => Assert.Equal((ApprovalStatus.Approved, firstBus.Id, first.Id, new TimeOnly(8, 34), new TimeOnly(9, 0)),
                (trip.Approval, trip.BusId, trip.DriverId, trip.StartTime, trip.EndTime)));
            Assert.All(assigned, trip => Assert.NotEqual(DayOfWeek.Saturday, trip.TripDate.DayOfWeek));
            Assert.Equal(11, (await trips.ListForDriverAsync(null, 1)).Total);
            Assert.Empty((await otherTrips.ListForDriverAsync(null, 1)).Items);

            // Only their own driver runs a trip, one at a time; the office cancels and deletes trips that have not run.
            Assert.NotEmpty(await otherTrips.StartAsync(assigned[0].Id));
            Assert.Empty(await trips.StartAsync(assigned[0].Id));
            Assert.NotEmpty(await trips.StartAsync(assigned[1].Id));
            Assert.NotEmpty(await officeTrips.DeleteAsync(assigned[0].Id));
            Assert.NotEmpty(await officeTrips.DisapproveAsync(assigned[0].Id, null));
            Assert.Empty(await trips.CompleteAsync(assigned[0].Id));
            Assert.Empty(await trips.CancelAsync(assigned[1].Id));
            Assert.Empty(await officeTrips.DisapproveAsync(assigned[2].Id, null));
            Assert.Equal("Trip cancelled", await LatestTitleAsync(first.UserId));
            Assert.Empty(await officeTrips.DeleteAsync(assigned[4].Id));
            Assert.Equal("Trip removed", await LatestTitleAsync(first.UserId));
            Assert.Contains("Trips use", Assert.Single(await officeSchedules.DeleteAsync(morning.Id)));
            Assert.Contains("upcoming", Assert.Single(await officeSchedules.DisapproveAsync(morning.Id, null)));

            // New travel times move the schedules and the trips still to run, keeping 9:00 AM and 4:00 PM; finished trips stay.
            await using (var retime = await session.Contexts.CreateDbContextAsync())
            {
                var stored = await retime.Routes.SingleAsync(record => record.Id == route.Id);
                stored.LegSeconds = [1200, 900];
                await RouteMapService.RetimeAsync(retime, stored, campus.Value, routing.Value.DwellSeconds);
                await retime.SaveChangesAsync();
            }

            mine = await schedules.ListMineAsync();
            Assert.Equal((new TimeOnly(8, 24), new TimeOnly(9, 0)), (mine.Schedules[0].Departure, mine.Schedules[0].Arrival));
            Assert.Equal((new TimeOnly(16, 0), new TimeOnly(16, 36)), (mine.Schedules[1].Departure, mine.Schedules[1].Arrival));
            var times = await db.Trips.AsNoTracking().Where(trip => trip.Id == assigned[0].Id || trip.Id == assigned[3].Id)
                .OrderBy(trip => trip.TripDate).Select(trip => trip.StartTime).ToListAsync();
            Assert.Equal([new TimeOnly(8, 34), new TimeOnly(8, 24)], times);

            // A route too long for the university's hours is refused with the reason, so the office can change its stops.
            await db.Routes.Where(record => record.Id == otherRoute.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(record => record.LegSeconds, new[] { 11_000, 900 }));
            Assert.Contains("before 6:00 AM", Assert.Single(await officeSchedules.AddAsync(Schedule(otherRoute.Id, TripDirection.ToCampus, Weekdays))));
            Assert.Contains("after 7:00 PM", Assert.Single(await officeSchedules.AddAsync(Schedule(otherRoute.Id, TripDirection.FromCampus, Weekdays))));

            // Two assignments for the same run at once: one trip is created and the other reports the clash.
            var day = from.AddDays(14);
            while (!Weekdays.HasFlag(TripManagement.DayOf(day))) day = day.AddDays(1);
            var raced = await Task.WhenAll(
                officeTrips.AssignAsync(new TripRequest { RouteId = route.Id, Runs = TripRuns.Morning, From = day }),
                officeTrips.AssignAsync(new TripRequest { RouteId = route.Id, Runs = TripRuns.Morning, From = day }));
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

    /// <summary>A route in service with two stops and a current plan: 10 and 15 minutes of travel.</summary>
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

    private static ScheduleInput Schedule(int routeId, TripDirection direction, OperatingDays days) =>
        new() { RouteId = routeId, Direction = direction, Days = days };
}
