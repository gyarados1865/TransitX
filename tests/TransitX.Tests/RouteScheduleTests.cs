using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TransitX.Models;
using TransitX.Services;
using TransitX.ViewModels;
using Xunit;

namespace TransitX.Tests;

[Collection("Portal workflow tests")]
public sealed class RouteScheduleTests(WebApplicationFactory<Program> application) : IClassFixture<WebApplicationFactory<Program>>
{
    [DatabaseFact]
    public async Task RouteStopsKeepOrderAndSchedulesValidateOperatingDays()
    {
        await using var session = await AdminTestSession.CreateAsync(application.Services);
        var routes = new RouteManagement(session.Access, session.Contexts);
        var schedules = new ScheduleManagement(session.Access, session.Contexts, Options.Create(new RoutingOptions()));
        var maps = RouteMapTesting.Create(session.Access, session.Contexts);
        var name = $"Route test {Guid.NewGuid():N}";
        Assert.Empty(await routes.SaveAsync(new RouteInput { Name = name, Start = "Campus", End = "Terminal" }));
        var route = Assert.Single((await routes.ListAsync(name, 1)).Items);
        try
        {
            Assert.Empty(await maps.AddStopAsync(route.Id, RouteMapTesting.Stop("Campus", 33.7000, 73.0200)));
            Assert.Empty(await maps.AddStopAsync(route.Id, RouteMapTesting.Stop("Library", 33.6900, 73.0300)));
            Assert.NotEmpty(await maps.AddStopAsync(route.Id, new StopDraft { Name = "" }));
            var stops = (await maps.GetAsync(route.Id))!.Stops;
            Assert.Equal(new[] { "Campus", "Library" }, stops.Select(stop => stop.Name));
            Assert.Empty(await maps.MoveStopAsync(route.Id, stops[1].Id, earlier: true));
            Assert.NotEmpty(await maps.MoveStopAsync(route.Id, stops[1].Id, earlier: true));
            Assert.Equal(new[] { "Library", "Campus" }, (await maps.GetAsync(route.Id))!.Stops.Select(stop => stop.Name));
            Assert.Empty(await maps.DeleteStopAsync(route.Id, stops[1].Id));
            Assert.Single((await maps.GetAsync(route.Id))!.Stops);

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
