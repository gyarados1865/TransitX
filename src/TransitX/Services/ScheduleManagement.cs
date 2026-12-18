using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;
using TransitX.ViewModels;

namespace TransitX.Services;

/// <summary>
/// Recurring runs. The transport office adds a morning and an evening schedule to each route in service. Their times are not
/// typed in: morning runs reach campus and evening runs leave it at the university's fixed hours, and the stop times follow
/// from the route's planned travel times. Drivers and students only see them.
/// </summary>
public sealed class ScheduleManagement(
    PortalAccess access, IDbContextFactory<ApplicationDbContext> contexts, IOptions<RoutingOptions> routing, IOptions<CampusOptions> campus)
{
    /// <summary>The signed-in driver's route and every schedule on it.</summary>
    public async Task<DriverScheduleList> ListMineAsync()
    {
        var userId = await access.RequireRoleAsync(PortalRoles.Driver);
        await using var db = await contexts.CreateDbContextAsync();
        var route = await db.Drivers.AsNoTracking().Where(driver => driver.UserId == userId && driver.IsActive && driver.Route != null)
            .Select(driver => new { driver.Route!.Id, driver.Route.RouteName, driver.Route.IsActive }).SingleOrDefaultAsync();
        if (route is null) return new(null, null, false, []);
        var rows = await Rows(db, db.Schedules.Where(schedule => schedule.RouteId == route.Id && schedule.IsActive)
            .OrderBy(schedule => schedule.Direction).ThenBy(schedule => schedule.DepartureTime).ThenBy(schedule => schedule.Id)).ToListAsync();
        return new(route.Id, route.RouteName, route.IsActive, rows);
    }

    /// <summary>
    /// Adds a morning or evening schedule to a route in service. The run is timed to the university's hours; a route too long
    /// to keep to them is refused with the reason, so the office can change its stops first.
    /// </summary>
    public async Task<IReadOnlyList<string>> AddAsync(ScheduleInput input)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        var errors = InputValidation.GetErrors(input);
        if (errors.Count > 0) return errors;
        if ((int)input.Days is < 1 or > 127) return ["Select at least one operating day."];

        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await TransportLocks.RouteAsync(db, input.RouteId);
        var route = await db.Routes.AsNoTracking().SingleOrDefaultAsync(record => record.Id == input.RouteId);
        if (route is null) return ["Choose a route."];
        if (!route.IsActive) return ["Put the route in service before adding its schedules."];
        if (await RouteMapService.CurrentLegsAsync(db, route.Id) is not { } legs) return ["Place every stop on the map so the route's times can be worked out."];
        if (UniversityHours.Problem(input.Direction, legs, routing.Value.DwellSeconds, campus.Value) is { } problem) return [problem];
        if (await db.Schedules.AnyAsync(schedule => schedule.RouteId == route.Id && schedule.Approval != ApprovalStatus.Rejected &&
            schedule.Direction == input.Direction && (schedule.OperatingDays & input.Days) != 0))
        {
            return [$"{route.RouteName} already has {(input.Direction == TripDirection.ToCampus ? "a morning" : "an evening")} run on one of those days."];
        }

        var times = UniversityHours.Times(input.Direction, legs, routing.Value.DwellSeconds, campus.Value);
        var schedule = new Schedule
        {
            RouteId = route.Id, Direction = input.Direction, DepartureTime = times.Departure, ExpectedArrivalTime = times.Arrival,
            OperatingDays = input.Days, IsActive = true, Approval = ApprovalStatus.Approved, ReviewedAt = DateTimeOffset.UtcNow
        };
        db.Schedules.Add(schedule);
        var description = Describe(schedule.Direction, schedule.DepartureTime, schedule.OperatingDays);
        var driver = await db.Drivers.Where(record => record.RouteId == route.Id).Select(record => record.UserId).FirstOrDefaultAsync();
        if (driver is not null)
        {
            await NotificationService.QueueAsync(db, [driver], NotificationKinds.Route, "Schedule assigned",
                $"The transport office added a {description} on {route.RouteName}.", "/driver/schedules");
        }

        await NotificationService.QueueForRouteStudentsAsync(db, route.Id, NotificationKinds.Route, "New schedule on your route",
            $"{route.RouteName}: {description}.", "/student/route");
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return [];
    }

    public async Task<IReadOnlyList<RouteChoice>> GetRoutesAsync()
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        return await db.Routes.AsNoTracking().OrderBy(route => route.RouteName)
            .Select(route => new RouteChoice(route.Id, route.RouteName, route.IsActive)).ToListAsync();
    }

    public async Task<TablePage<ScheduleRow>> ListAsync(int routeId, ApprovalStatus? approval, int page)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        var schedules = db.Schedules.AsNoTracking();
        if (routeId > 0) schedules = schedules.Where(schedule => schedule.RouteId == routeId);
        if (approval is ApprovalStatus filter) schedules = schedules.Where(schedule => schedule.Approval == filter);
        return await Rows(db, schedules
            .OrderBy(schedule => schedule.Approval == ApprovalStatus.Pending ? 0 : schedule.Approval == ApprovalStatus.Approved ? 1 : 2)
            .ThenBy(schedule => schedule.Route.RouteName).ThenBy(schedule => schedule.Direction).ThenBy(schedule => schedule.DepartureTime)
            .ThenBy(schedule => schedule.Id)).GetPageAsync(page);
    }

    /// <summary>
    /// Puts a schedule back in service, or approves one a driver sent before the office took over, timed to the university's
    /// hours, and tells the route's riders.
    /// </summary>
    public Task<IReadOnlyList<string>> ApproveAsync(int id) => ReviewAsync(id, async (db, schedule) =>
    {
        if (schedule.Approval == ApprovalStatus.Approved) return ["This schedule is already in service."];
        if (!await db.Routes.AnyAsync(route => route.Id == schedule.RouteId && route.IsActive))
        {
            return ["The schedule's route is not in service. Put the route in service first."];
        }

        if (await RouteMapService.CurrentLegsAsync(db, schedule.RouteId) is not { } legs) return ["Place every stop on the map first."];
        if (UniversityHours.Problem(schedule.Direction, legs, routing.Value.DwellSeconds, campus.Value) is { } problem) return [problem];
        if (await db.Schedules.AnyAsync(other => other.RouteId == schedule.RouteId && other.Id != schedule.Id &&
            other.Approval != ApprovalStatus.Rejected && other.Direction == schedule.Direction && (other.OperatingDays & schedule.OperatingDays) != 0))
        {
            return ["The route already has a run in this direction on one of those days."];
        }

        var times = UniversityHours.Times(schedule.Direction, legs, routing.Value.DwellSeconds, campus.Value);
        schedule.DepartureTime = times.Departure;
        schedule.ExpectedArrivalTime = times.Arrival;
        schedule.Approval = ApprovalStatus.Approved;
        schedule.IsActive = true;
        schedule.ReviewNote = null;
        var routeName = await db.Routes.Where(route => route.Id == schedule.RouteId).Select(route => route.RouteName).SingleAsync();
        await NotificationService.QueueForRouteStudentsAsync(db, schedule.RouteId, NotificationKinds.Route, "New schedule on your route",
            $"{routeName}: {Describe(schedule.Direction, schedule.DepartureTime, schedule.OperatingDays)}.", "/student/route");
        return [];
    }, "Schedule in service", schedule => $"Your {Describe(schedule.Direction, schedule.DepartureTime, schedule.OperatingDays)} is in service.");

    /// <summary>Takes a schedule out of service, once none of its trips are still to run.</summary>
    public Task<IReadOnlyList<string>> DisapproveAsync(int id, string? note) => ReviewAsync(id, async (db, schedule) =>
    {
        if (schedule.Approval is not (ApprovalStatus.Pending or ApprovalStatus.Approved)) return ["This schedule is already out of service."];
        if (schedule.Approval == ApprovalStatus.Approved && await db.Trips.AnyAsync(trip => trip.ScheduleId == id &&
            trip.Approval != ApprovalStatus.Rejected && (trip.Status == TripStatus.Scheduled || trip.Status == TripStatus.InProgress)))
        {
            return ["This schedule has upcoming trips. Cancel or delete them first."];
        }

        schedule.Approval = ApprovalStatus.Rejected;
        schedule.IsActive = false;
        schedule.ReviewNote = ReviewText.Note(note);
        return [];
    }, "Schedule out of service", schedule => ReviewText.Rejected(
        $"Your {Describe(schedule.Direction, schedule.DepartureTime, schedule.OperatingDays)} was taken out of service", schedule.ReviewNote,
        "The transport office will tell you when it runs again."));

    /// <summary>Deletes a schedule that no trip uses.</summary>
    public async Task<IReadOnlyList<string>> DeleteAsync(int id)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await TransportLocks.ScheduleAsync(db, id);
        var schedule = await db.Schedules.SingleOrDefaultAsync(record => record.Id == id);
        if (schedule is null) return ["The schedule was not found."];
        if (await db.Trips.AnyAsync(trip => trip.ScheduleId == id)) return ["Trips use this schedule, so it cannot be deleted. Take it out of service instead."];
        var driver = await db.Drivers.Where(record => record.RouteId == schedule.RouteId).Select(record => record.UserId).FirstOrDefaultAsync();
        if (driver is not null)
        {
            await NotificationService.QueueAsync(db, [driver], NotificationKinds.Route, "Schedule removed",
                $"The transport office removed your {Describe(schedule.Direction, schedule.DepartureTime, schedule.OperatingDays)}.", "/driver/schedules");
        }

        db.Schedules.Remove(schedule);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return [];
    }

    /// <summary>For example "morning run at 8:35 AM, Mon–Fri".</summary>
    public static string Describe(TripDirection direction, TimeOnly departure, OperatingDays days) =>
        $"{(direction == TripDirection.ToCampus ? "morning" : "evening")} run at {TimeText.Of(departure)}, {RouteTimetable.Days(days)}";

    private async Task<IReadOnlyList<string>> ReviewAsync(int id, Func<ApplicationDbContext, Schedule, Task<IReadOnlyList<string>>> decide,
        string title, Func<Schedule, string> message)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await TransportLocks.ScheduleAsync(db, id);
        var schedule = await db.Schedules.SingleOrDefaultAsync(record => record.Id == id);
        if (schedule is null) return ["The schedule was not found."];
        await TransportLocks.RouteAsync(db, schedule.RouteId);
        var errors = await decide(db, schedule);
        if (errors.Count > 0) return errors;

        schedule.ReviewedAt = DateTimeOffset.UtcNow;
        var driver = await db.Drivers.Where(record => record.RouteId == schedule.RouteId).Select(record => record.UserId).FirstOrDefaultAsync();
        if (driver is not null) await NotificationService.QueueAsync(db, [driver], NotificationKinds.Route, title, message(schedule), "/driver/schedules");
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return [];
    }

    private static IQueryable<ScheduleRow> Rows(ApplicationDbContext db, IQueryable<Schedule> schedules) =>
        schedules.Select(schedule => new ScheduleRow(schedule.Id, schedule.RouteId, schedule.Route.RouteName, schedule.DepartureTime,
            schedule.ExpectedArrivalTime, schedule.OperatingDays, schedule.IsActive, schedule.Direction, schedule.Approval, schedule.ReviewNote,
            db.Drivers.Where(driver => driver.RouteId == schedule.RouteId).Select(driver => driver.User.FullName).FirstOrDefault()));
}

public sealed record ScheduleRow(int Id, int RouteId, string Route, TimeOnly Departure, TimeOnly Arrival, OperatingDays Days, bool IsActive,
    TripDirection Direction, ApprovalStatus Approval, string? ReviewNote, string? Driver);

/// <summary>The driver's route, whether it is in service, and the schedules the office assigned to it.</summary>
public sealed record DriverScheduleList(int? RouteId, string? RouteName, bool RouteInService, IReadOnlyList<ScheduleRow> Schedules);
