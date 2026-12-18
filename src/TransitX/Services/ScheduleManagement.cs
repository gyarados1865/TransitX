using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;
using TransitX.ViewModels;

namespace TransitX.Services;

/// <summary>
/// Recurring departures. A driver requests morning (home to campus) and evening (campus to home) schedules on their approved
/// route; the transport office approves, disapproves or deletes them but never writes them.
/// </summary>
public sealed class ScheduleManagement(
    PortalAccess access, IDbContextFactory<ApplicationDbContext> contexts, IOptions<RoutingOptions> routing)
{
    /// <summary>The signed-in driver's route and every schedule on it, newest requests first among those waiting.</summary>
    public async Task<DriverScheduleList> ListMineAsync()
    {
        var userId = await access.RequireRoleAsync(PortalRoles.Driver);
        await using var db = await contexts.CreateDbContextAsync();
        var route = await db.Drivers.AsNoTracking().Where(driver => driver.UserId == userId && driver.IsActive && driver.Route != null)
            .Select(driver => new { driver.Route!.Id, driver.Route.RouteName, driver.Route.Approval }).SingleOrDefaultAsync();
        if (route is null) return new(null, null, false, false, []);
        var planned = await RouteMapService.CurrentLegsAsync(db, route.Id) is not null;
        var rows = await Rows(db, db.Schedules.Where(schedule => schedule.RouteId == route.Id)
            .OrderBy(schedule => schedule.Direction).ThenBy(schedule => schedule.DepartureTime).ThenBy(schedule => schedule.Id)).ToListAsync();
        return new(route.Id, route.RouteName, route.Approval == ApprovalStatus.Approved, planned, rows);
    }

    /// <summary>
    /// Requests a new schedule, or changes one that is waiting or was not approved, on the driver's own approved route.
    /// The arrival is calculated from the route plan.
    /// </summary>
    public async Task<IReadOnlyList<string>> RequestAsync(ScheduleInput input)
    {
        var userId = await access.RequireRoleAsync(PortalRoles.Driver);
        var errors = InputValidation.GetErrors(input);
        if (errors.Count > 0) return errors;
        if ((int)input.Days is < 1 or > 127) return ["Select at least one operating day."];

        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var driver = await db.Drivers.AsNoTracking().Where(record => record.UserId == userId && record.IsActive)
            .Select(record => new { record.RouteId, record.User.FullName }).SingleOrDefaultAsync() ?? throw new UnauthorizedAccessException();
        if (driver.RouteId is not int routeId) return ["Create your route and have it approved before adding schedules."];
        await TransportLocks.RouteAsync(db, routeId);
        var route = await db.Routes.AsNoTracking().SingleAsync(record => record.Id == routeId);
        if (route.Approval != ApprovalStatus.Approved) return ["Your route must be approved before you add schedules."];
        if (await RouteMapService.CurrentLegsAsync(db, routeId) is not { } legs) return ["Your route needs planning again before you add schedules."];

        var arrival = RouteTimetable.Build(input.Departure, input.Direction, legs, routing.Value.DwellSeconds).Arrival;
        if (arrival == input.Departure) return ["Choose a departure time that gives the run time to finish."];
        if (await db.Schedules.AnyAsync(schedule => schedule.RouteId == routeId && schedule.Id != input.Id &&
            schedule.Approval != ApprovalStatus.Rejected && schedule.Direction == input.Direction &&
            schedule.DepartureTime == input.Departure && (schedule.OperatingDays & input.Days) != 0))
        {
            return ["You already have a schedule leaving at that time on one of those days."];
        }

        Schedule? schedule;
        if (input.Id == 0)
        {
            schedule = new Schedule { RouteId = routeId };
            db.Schedules.Add(schedule);
        }
        else
        {
            await TransportLocks.ScheduleAsync(db, input.Id);
            schedule = await db.Schedules.SingleOrDefaultAsync(record => record.Id == input.Id && record.RouteId == routeId);
            if (schedule is null) return ["The schedule was not found on your route."];
            if (schedule.Approval == ApprovalStatus.Approved) return ["Approved schedules cannot be changed. Request a new one instead."];
        }

        schedule.Direction = input.Direction;
        schedule.DepartureTime = input.Departure;
        schedule.ExpectedArrivalTime = arrival;
        schedule.OperatingDays = input.Days;
        schedule.IsActive = false;
        schedule.Approval = ApprovalStatus.Pending;
        schedule.SubmittedAt = DateTimeOffset.UtcNow;
        schedule.ReviewNote = null;
        schedule.ReviewedAt = null;
        await NotificationService.QueueForRoleAsync(db, PortalRoles.Admin, NotificationKinds.Route, "Schedule waiting for approval",
            $"{driver.FullName} requested {Describe(input.Direction, input.Departure, input.Days)} on {route.RouteName}.", "/admin/schedules");
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return [];
    }

    /// <summary>Removes one of the driver's own schedules that is waiting or was not approved.</summary>
    public async Task<IReadOnlyList<string>> WithdrawAsync(int id)
    {
        var userId = await access.RequireRoleAsync(PortalRoles.Driver);
        await using var db = await contexts.CreateDbContextAsync();
        var deleted = await db.Schedules.Where(schedule => schedule.Id == id && schedule.Approval != ApprovalStatus.Approved &&
                db.Drivers.Any(driver => driver.UserId == userId && driver.IsActive && driver.RouteId == schedule.RouteId) &&
                !db.Trips.Any(trip => trip.ScheduleId == schedule.Id))
            .ExecuteDeleteAsync();
        return deleted == 1 ? [] : ["Only your own schedules that are waiting or were not approved can be withdrawn."];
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

    /// <summary>Puts a waiting schedule in service on an approved route and tells the route's riders.</summary>
    public Task<IReadOnlyList<string>> ApproveAsync(int id) => ReviewAsync(id, async (db, schedule) =>
    {
        if (schedule.Approval != ApprovalStatus.Pending) return ["Only a schedule waiting for approval can be approved."];
        if (!await db.Routes.AnyAsync(route => route.Id == schedule.RouteId && route.IsActive))
        {
            return ["The schedule's route is not in service. Approve the route first."];
        }

        schedule.Approval = ApprovalStatus.Approved;
        schedule.IsActive = true;
        schedule.ReviewNote = null;
        var routeName = await db.Routes.Where(route => route.Id == schedule.RouteId).Select(route => route.RouteName).SingleAsync();
        await NotificationService.QueueForRouteStudentsAsync(db, schedule.RouteId, NotificationKinds.Route, "New schedule on your route",
            $"{routeName}: {Describe(schedule.Direction, schedule.DepartureTime, schedule.OperatingDays)}.", "/student/route");
        return [];
    }, "Schedule approved", schedule => $"Your {Describe(schedule.Direction, schedule.DepartureTime, schedule.OperatingDays)} is approved. You can now request its trips.");

    /// <summary>Sends a schedule back to its driver. An approved one can be withdrawn only before its upcoming trips run.</summary>
    public Task<IReadOnlyList<string>> DisapproveAsync(int id, string? note) => ReviewAsync(id, async (db, schedule) =>
    {
        if (schedule.Approval is not (ApprovalStatus.Pending or ApprovalStatus.Approved)) return ["This schedule is not waiting for a decision."];
        if (schedule.Approval == ApprovalStatus.Approved && await db.Trips.AnyAsync(trip => trip.ScheduleId == id &&
            trip.Approval != ApprovalStatus.Rejected && (trip.Status == TripStatus.Scheduled || trip.Status == TripStatus.InProgress)))
        {
            return ["This schedule has upcoming trips. Disapprove or delete them first."];
        }

        schedule.Approval = ApprovalStatus.Rejected;
        schedule.IsActive = false;
        schedule.ReviewNote = ReviewText.Note(note);
        return [];
    }, "Schedule not approved", schedule => ReviewText.Rejected(
        $"Your {Describe(schedule.Direction, schedule.DepartureTime, schedule.OperatingDays)} was not approved", schedule.ReviewNote,
        "Change it on the Schedules page and it goes back for review."));

    /// <summary>Deletes a schedule that no trip uses.</summary>
    public async Task<IReadOnlyList<string>> DeleteAsync(int id)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await TransportLocks.ScheduleAsync(db, id);
        var schedule = await db.Schedules.SingleOrDefaultAsync(record => record.Id == id);
        if (schedule is null) return ["The schedule was not found."];
        if (await db.Trips.AnyAsync(trip => trip.ScheduleId == id)) return ["Trips use this schedule, so it cannot be deleted. Disapprove it instead."];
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

    /// <summary>For example "morning run at 07:00, Mon–Fri".</summary>
    public static string Describe(TripDirection direction, TimeOnly departure, OperatingDays days) =>
        $"{(direction == TripDirection.ToCampus ? "morning" : "evening")} run at {departure:HH\\:mm}, {RouteTimetable.Days(days)}";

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

/// <summary>The driver's route and schedules. A route must be approved and planned before schedules can be requested.</summary>
public sealed record DriverScheduleList(int? RouteId, string? RouteName, bool RouteApproved, bool RoutePlanned, IReadOnlyList<ScheduleRow> Schedules)
{
    public bool CanRequest => RouteApproved && RoutePlanned;
}
