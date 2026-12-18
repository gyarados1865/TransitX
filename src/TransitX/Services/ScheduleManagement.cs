using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;
using TransitX.ViewModels;

namespace TransitX.Services;

public sealed class ScheduleManagement(
    PortalAccess access, IDbContextFactory<ApplicationDbContext> contexts, IOptions<RoutingOptions> routing)
{
    public async Task<IReadOnlyList<RouteChoice>> GetRoutesAsync()
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        return await db.Routes.AsNoTracking().OrderBy(route => route.RouteName)
            .Select(route => new RouteChoice(route.Id, route.RouteName, route.IsActive)).ToListAsync();
    }

    public async Task<TablePage<ScheduleRow>> ListAsync(int routeId, int page)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        var schedules = db.Schedules.AsNoTracking();
        if (routeId > 0) schedules = schedules.Where(schedule => schedule.RouteId == routeId);
        return await schedules.OrderBy(schedule => schedule.Route.RouteName).ThenBy(schedule => schedule.DepartureTime)
            .ThenBy(schedule => schedule.Id).Select(schedule => new ScheduleRow(schedule.Id, schedule.RouteId,
                schedule.Route.RouteName, schedule.DepartureTime, schedule.ExpectedArrivalTime, schedule.OperatingDays,
                schedule.IsActive, schedule.Direction)).GetPageAsync(page);
    }

    public async Task<IReadOnlyList<string>> SaveAsync(ScheduleInput input)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        var errors = InputValidation.GetErrors(input);
        if (errors.Count > 0) return errors;
        if ((int)input.Days is < 1 or > 127) return ["Select at least one operating day."];
        if (input.Departure == input.Arrival) return ["Departure and arrival must differ."];

        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await TransportLocks.RouteAsync(db, input.RouteId);
        var route = await db.Routes.FindAsync(input.RouteId);
        if (route is null || (input.IsActive && !route.IsActive))
        {
            return ["Choose an active route for an active schedule."];
        }

        Schedule? schedule;
        if (input.Id == 0)
        {
            schedule = new Schedule();
            db.Schedules.Add(schedule);
        }
        else
        {
            await TransportLocks.ScheduleAsync(db, input.Id);
            schedule = await db.Schedules.FindAsync(input.Id);
            if (schedule is null) return ["The schedule was not found."];
            if (schedule.RouteId != input.RouteId && await db.Trips.AnyAsync(trip => trip.ScheduleId == input.Id))
            {
                return ["A schedule with trip history must keep its original route."];
            }
        }

        schedule.RouteId = input.RouteId;
        schedule.DepartureTime = input.Departure;
        schedule.ExpectedArrivalTime = input.Arrival;
        schedule.Direction = input.Direction;
        // A planned route sets the arrival from its stops; otherwise the entered arrival stands.
        if (await RouteMapService.CurrentLegsAsync(db, input.RouteId) is { } legs)
        {
            var arrival = RouteTimetable.Build(input.Departure, input.Direction, legs, routing.Value.DwellSeconds).Arrival;
            if (arrival != input.Departure) schedule.ExpectedArrivalTime = arrival;
        }
        schedule.OperatingDays = input.Days;
        schedule.IsActive = input.IsActive;
        schedule.Approval = input.IsActive ? ApprovalStatus.Approved : ApprovalStatus.Rejected;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return [];
    }
}

public sealed record ScheduleRow(int Id, int RouteId, string Route, TimeOnly Departure, TimeOnly Arrival, OperatingDays Days, bool IsActive,
    TripDirection Direction = TripDirection.ToCampus);
