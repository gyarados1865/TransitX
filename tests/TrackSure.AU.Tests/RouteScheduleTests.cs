using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using TrackSure.AU.Models;
using TrackSure.AU.Services;
using TrackSure.AU.ViewModels;
using Xunit;

namespace TrackSure.AU.Tests;

[Collection("Portal workflow tests")]
public sealed class RouteScheduleTests(WebApplicationFactory<Program> application) : IClassFixture<WebApplicationFactory<Program>>
{
    [DatabaseFact]
    public async Task RouteStopsKeepOrderAndSchedulesValidateOperatingDays()
    {
        await using var session = await AdminTestSession.CreateAsync(application.Services);
        var routes = new RouteManagement(session.Access, session.Contexts);
        var schedules = new ScheduleManagement(session.Access, session.Contexts);
        var name = $"Route test {Guid.NewGuid():N}";
        Assert.Empty(await routes.SaveAsync(new RouteInput { Name = name, Start = "Campus", End = "Terminal" }));
        var route = Assert.Single((await routes.ListAsync(name, 1)).Items);
        try
        {
            Assert.Empty(await routes.SaveStopAsync(route.Id, new StopInput { Name = "Campus", Order = 1 }));
            Assert.Empty(await routes.SaveStopAsync(route.Id, new StopInput { Name = "Library", Order = 2 }));
            Assert.NotEmpty(await routes.SaveStopAsync(route.Id, new StopInput { Name = "Duplicate position", Order = 2 }));
            var stops = await routes.GetStopsAsync(route.Id);
            Assert.Equal(new[] { "Campus", "Library" }, stops.Select(stop => stop.Name));
            Assert.Empty(await routes.MoveStopAsync(route.Id, stops[1].Id, earlier: true));
            Assert.Equal(new[] { "Library", "Campus" }, (await routes.GetStopsAsync(route.Id)).Select(stop => stop.Name));
            Assert.Empty(await routes.DeleteStopAsync(route.Id, stops[1].Id));
            Assert.Single(await routes.GetStopsAsync(route.Id));

            var input = new ScheduleInput { RouteId = route.Id, Departure = new(23, 30), Arrival = new(0, 30) };
            Assert.NotEmpty(await schedules.SaveAsync(input));
            input.Days = OperatingDays.Monday | OperatingDays.Wednesday;
            Assert.Empty(await schedules.SaveAsync(input));
            var schedule = Assert.Single((await schedules.ListAsync(route.Id, 1)).Items);
            Assert.Equal(OperatingDays.Monday | OperatingDays.Wednesday, schedule.Days);

            Assert.Empty(await routes.SaveAsync(new RouteInput
            {
                Id = route.Id, Name = route.Name, Start = route.Start, End = route.End, IsActive = false
            }));
            var edit = new ScheduleInput
            {
                Id = schedule.Id, RouteId = route.Id, Departure = schedule.Departure,
                Arrival = schedule.Arrival, Days = schedule.Days
            };
            Assert.NotEmpty(await schedules.SaveAsync(edit));
            edit.IsActive = false;
            Assert.Empty(await schedules.SaveAsync(edit));
            Assert.False(Assert.Single((await schedules.ListAsync(route.Id, 1)).Items).IsActive);
        }
        finally
        {
            var db = session.Database;
            await db.Schedules.Where(schedule => schedule.RouteId == route.Id).ExecuteDeleteAsync();
            await db.RouteStops.Where(stop => stop.RouteId == route.Id).ExecuteDeleteAsync();
            await db.Routes.Where(record => record.Id == route.Id).ExecuteDeleteAsync();
        }
    }
}
