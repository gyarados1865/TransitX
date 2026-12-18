using Microsoft.EntityFrameworkCore;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;
using TransitX.ViewModels;

namespace TransitX.Services;

/// <summary>
/// The transport office's list of routes. The office plans each route on the map (see <see cref="RouteMapService"/>), then
/// puts it in service, takes it out of service or deletes it here. Approval is the route being in service.
/// </summary>
public sealed class RouteManagement(PortalAccess access, IDbContextFactory<ApplicationDbContext> contexts)
{
    public async Task<TablePage<RouteRow>> ListAsync(string? search, ApprovalStatus? approval, int page)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        var routes = db.Routes.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = TableQueries.ContainsPattern(search);
            routes = routes.Where(route => EF.Functions.ILike(route.RouteName, pattern) || EF.Functions.ILike(route.StartPoint, pattern) ||
                db.Drivers.Any(driver => driver.RouteId == route.Id && EF.Functions.ILike(driver.User.FullName, pattern)));
        }

        if (approval is ApprovalStatus filter) routes = routes.Where(route => route.Approval == filter);
        return await routes
            .OrderBy(route => route.Approval == ApprovalStatus.Pending ? 0 : route.Approval == ApprovalStatus.Approved ? 1 : 2)
            .ThenBy(route => route.SubmittedAt).ThenBy(route => route.RouteName).ThenBy(route => route.Id)
            .Select(route => new RouteRow(route.Id, route.RouteName, route.StartPoint,
                db.Drivers.Where(driver => driver.RouteId == route.Id).Select(driver => driver.User.FullName).FirstOrDefault(),
                route.Stops.Count, db.Students.Count(student => student.RouteId == route.Id), route.Approval, route.SubmittedAt,
                route.ReviewNote)).GetPageAsync(page);
    }

    /// <summary>Puts a planned route in service (approves it) and gives its students their nearest stops.</summary>
    public Task<IReadOnlyList<string>> ApproveAsync(int id) => ReviewAsync(id, async (db, route) =>
    {
        if (route.Approval == ApprovalStatus.Approved) return ["This route is already in service."];
        if (await RouteMapService.CurrentLegsAsync(db, id) is null)
        {
            return ["Place every stop on the map before putting the route in service."];
        }

        route.Approval = ApprovalStatus.Approved;
        route.IsActive = true;
        route.ReviewNote = null;
        return [];
    }, "Route in service", route => $"{route.RouteName} is in service. Its stops and times are on My route.");

    /// <summary>Takes a route out of service (disapproves it). A route in service can be withdrawn only before its upcoming trips run.</summary>
    public Task<IReadOnlyList<string>> DisapproveAsync(int id, string? note) => ReviewAsync(id, async (db, route) =>
    {
        if (route.Approval is not (ApprovalStatus.Pending or ApprovalStatus.Approved)) return ["This route is not in service."];
        if (route.Approval == ApprovalStatus.Approved && await HasUpcomingTripsAsync(db, id))
        {
            return ["This route has upcoming trips. Cancel or delete them before taking the route out of service."];
        }

        route.Approval = ApprovalStatus.Rejected;
        route.IsActive = false;
        route.ReviewNote = ReviewText.Note(note);
        return [];
    }, "Route out of service", route => ReviewText.Rejected($"{route.RouteName} is out of service", route.ReviewNote,
        "The transport office will tell you when it returns."));

    /// <summary>Deletes a route with no trip history and no students, with its stops and schedules.</summary>
    public async Task<IReadOnlyList<string>> DeleteAsync(int id)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await TransportLocks.RouteAsync(db, id);
        var route = await db.Routes.SingleOrDefaultAsync(record => record.Id == id);
        if (route is null) return ["The route was not found."];
        if (await db.Trips.AnyAsync(trip => trip.RouteId == id)) return ["This route has trip history, so it cannot be deleted. Take it out of service instead."];
        var riders = await db.Students.CountAsync(student => student.RouteId == id);
        if (riders > 0) return [$"{riders} {(riders == 1 ? "student rides" : "students ride")} this route. Move them to another route before deleting it."];

        var driver = await db.Drivers.Where(record => record.RouteId == id).Select(record => record.UserId).FirstOrDefaultAsync();
        if (driver is not null)
        {
            await NotificationService.QueueAsync(db, [driver], NotificationKinds.Route, "Route removed",
                $"The transport office removed {route.RouteName}. It will assign your next route.", "/driver/route");
            await db.SaveChangesAsync();
        }

        await db.Schedules.Where(schedule => schedule.RouteId == id).ExecuteDeleteAsync();
        await db.RouteStops.Where(stop => stop.RouteId == id).ExecuteDeleteAsync();
        await db.Routes.Where(record => record.Id == id).ExecuteDeleteAsync();
        await transaction.CommitAsync();
        return [];
    }

    internal static Task<bool> HasUpcomingTripsAsync(ApplicationDbContext db, int routeId) =>
        db.Trips.AnyAsync(trip => trip.RouteId == routeId && trip.Approval != ApprovalStatus.Rejected &&
            (trip.Status == TripStatus.Scheduled || trip.Status == TripStatus.InProgress));

    private async Task<IReadOnlyList<string>> ReviewAsync(int id, Func<ApplicationDbContext, TransportRoute, Task<IReadOnlyList<string>>> decide,
        string title, Func<TransportRoute, string> message)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await TransportLocks.RouteAsync(db, id);
        var route = await db.Routes.SingleOrDefaultAsync(record => record.Id == id);
        if (route is null) return ["The route was not found."];
        var errors = await decide(db, route);
        if (errors.Count > 0) return errors;

        route.ReviewedAt = DateTimeOffset.UtcNow;
        var driver = await db.Drivers.Where(record => record.RouteId == id).Select(record => record.UserId).FirstOrDefaultAsync();
        if (driver is not null) await NotificationService.QueueAsync(db, [driver], NotificationKinds.Route, title, message(route), "/driver/route");
        await db.SaveChangesAsync();
        if (route.IsActive) await RouteMapService.ReassignStudentsAsync(db, id);
        await transaction.CommitAsync();
        return [];
    }
}

/// <summary>Wording shared by the office's approval decisions.</summary>
internal static class ReviewText
{
    public const int NoteLength = 300;

    public static string? Note(string? note) =>
        string.IsNullOrWhiteSpace(note) ? null : note.Trim() is { Length: > NoteLength } text ? text[..NoteLength] : note.Trim();

    public static string Rejected(string what, string? note, string next) =>
        note is null ? $"{what}. {next}" : $"{what}: {note} {next}";
}

public sealed record RouteRow(int Id, string Name, string StartArea, string? Driver, int StopCount, int Riders,
    ApprovalStatus Approval, DateTimeOffset? SubmittedAt, string? ReviewNote);

public sealed record RouteChoice(int Id, string Name, bool IsActive);
