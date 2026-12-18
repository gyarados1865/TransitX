using Microsoft.EntityFrameworkCore;
using Npgsql;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;
using TransitX.ViewModels;

namespace TransitX.Services;

/// <summary>
/// Trips. A driver requests trips from their approved schedules with their own bus; the transport office approves, disapproves
/// or deletes them. Only approved trips run, and only the driver starts, finishes or cancels them.
/// </summary>
public sealed class TripManagement(PortalAccess access, IDbContextFactory<ApplicationDbContext> contexts, TransportClock clock)
{
    /// <summary>The most trips one request can create, about a month of daily runs.</summary>
    public const int MaxDaysPerRequest = 31;

    public async Task<TablePage<TripRow>> ListForAdminAsync(string? search, TripStatus? status, ApprovalStatus? approval, int page)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        var trips = db.Trips.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = TableQueries.ContainsPattern(search);
            trips = trips.Where(trip => EF.Functions.ILike(trip.Route.RouteName, pattern) ||
                EF.Functions.ILike(trip.Bus.RegistrationNumber, pattern) || EF.Functions.ILike(trip.Driver.User.FullName, pattern));
        }

        if (approval is ApprovalStatus filter) trips = trips.Where(trip => trip.Approval == filter);
        if (status is TripStatus state) trips = trips.Where(trip => trip.Status == state);
        // Waiting requests first, soonest first; then everything else, newest first.
        return await ProjectRows(trips.OrderBy(trip => trip.Approval == ApprovalStatus.Pending ? 0 : 1)
            .ThenBy(trip => trip.Approval == ApprovalStatus.Pending ? trip.TripDate : DateOnly.MinValue)
            .ThenByDescending(trip => trip.TripDate).ThenByDescending(trip => trip.StartTime).ThenByDescending(trip => trip.Id))
            .GetPageAsync(page);
    }

    public async Task<TablePage<TripRow>> ListForDriverAsync(TripStatus? status, int page)
    {
        var user = await access.RequireRoleAsync(PortalRoles.Driver);
        await using var db = await contexts.CreateDbContextAsync();
        var trips = db.Trips.AsNoTracking().Where(trip => trip.Driver.UserId == user && trip.Driver.IsActive);
        if (status is TripStatus filter) trips = trips.Where(trip => trip.Status == filter);
        return await ProjectRows(trips.OrderByDescending(trip => trip.TripDate).ThenByDescending(trip => trip.StartTime)
            .ThenByDescending(trip => trip.Id)).GetPageAsync(page);
    }

    /// <summary>What the signed-in driver needs to request trips: their bus and the approved schedules on their route.</summary>
    public async Task<DriverTripOptions> GetDriverOptionsAsync()
    {
        var user = await access.RequireRoleAsync(PortalRoles.Driver);
        await using var db = await contexts.CreateDbContextAsync();
        var driver = await db.Drivers.AsNoTracking().Where(record => record.UserId == user && record.IsActive)
            .Select(record => new
            {
                record.RouteId,
                RouteApproved = record.Route != null && record.Route.Approval == ApprovalStatus.Approved,
                Bus = record.Bus == null ? null : record.Bus.RegistrationNumber,
                BusActive = record.Bus != null && record.Bus.Status == BusStatus.Active
            }).SingleOrDefaultAsync() ?? throw new UnauthorizedAccessException();
        var schedules = driver.RouteId is int routeId && driver.RouteApproved
            ? await db.Schedules.AsNoTracking().Where(schedule => schedule.RouteId == routeId && schedule.IsActive)
                .OrderBy(schedule => schedule.Direction).ThenBy(schedule => schedule.DepartureTime)
                .Select(schedule => new TripScheduleOption(schedule.Id, schedule.Direction, schedule.DepartureTime,
                    schedule.ExpectedArrivalTime, schedule.OperatingDays)).ToListAsync()
            : [];
        return new(driver.RouteId is not null, driver.RouteApproved, driver.Bus, driver.BusActive, schedules, Today);
    }

    /// <summary>
    /// Requests a trip on every day the schedule runs between the two dates, with the driver's bus. Days that clash with
    /// another trip for the bus or the driver are skipped and reported; the rest wait for the office.
    /// </summary>
    public async Task<TripRequestResult> RequestAsync(TripRequest input)
    {
        var user = await access.RequireRoleAsync(PortalRoles.Driver);
        var errors = InputValidation.GetErrors(input);
        if (errors.Count > 0) return new(0, [], errors);
        var from = input.From!.Value;
        var to = input.To ?? from;
        if (to < from) return new(0, [], ["The last date must be on or after the first date."]);
        if (from < Today) return new(0, [], ["Trips can only be requested from today onwards."]);
        if (to.DayNumber - from.DayNumber >= MaxDaysPerRequest) return new(0, [], [$"Request at most {MaxDaysPerRequest} days at a time."]);

        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var driver = await db.Drivers.AsNoTracking().Where(record => record.UserId == user && record.IsActive)
            .Select(record => new { record.Id, record.RouteId, record.BusId, record.User.FullName }).SingleOrDefaultAsync()
            ?? throw new UnauthorizedAccessException();
        if (driver.BusId is not int busId) return new(0, [], ["You have no bus yet. The transport office assigns one when a bus is free."]);
        await TransportLocks.DriverAsync(db, driver.Id);
        await TransportLocks.BusAsync(db, busId);
        await TransportLocks.ScheduleAsync(db, input.ScheduleId);
        if (!await db.Buses.AnyAsync(bus => bus.Id == busId && bus.Status == BusStatus.Active))
        {
            return new(0, [], ["Your bus is not in service. Ask the transport office about it."]);
        }

        var schedule = await db.Schedules.AsNoTracking().Where(record => record.Id == input.ScheduleId && record.RouteId == driver.RouteId &&
                record.IsActive && record.Route.IsActive)
            .Select(record => new { record.Id, record.RouteId, record.Route.RouteName, record.DepartureTime, record.ExpectedArrivalTime,
                record.OperatingDays, record.Direction }).SingleOrDefaultAsync();
        if (schedule is null) return new(0, [], ["Choose one of your approved schedules."]);

        var created = new List<Trip>();
        var skipped = new List<DateOnly>();
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            if (!schedule.OperatingDays.HasFlag(DayOf(day))) continue;
            var trip = new Trip
            {
                BusId = busId, DriverId = driver.Id, RouteId = schedule.RouteId, ScheduleId = schedule.Id, TripDate = day,
                StartTime = schedule.DepartureTime, EndTime = schedule.ExpectedArrivalTime,
                Approval = ApprovalStatus.Pending, SubmittedAt = DateTimeOffset.UtcNow
            };
            // Each day gets its own savepoint, so a clash skips that day and keeps the others.
            await transaction.CreateSavepointAsync("trip");
            db.Trips.Add(trip);
            try
            {
                await db.SaveChangesAsync();
                created.Add(trip);
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException
                { SqlState: PostgresErrorCodes.ExclusionViolation })
            {
                await transaction.RollbackToSavepointAsync("trip");
                db.Entry(trip).State = EntityState.Detached;
                skipped.Add(day);
            }
        }

        if (created.Count == 0)
        {
            return new(0, skipped, [skipped.Count == 0
                ? "The schedule does not run on any of those days."
                : "You or your bus already have a trip at that time on every one of those days."]);
        }

        var span = created.Count == 1 ? $"{created[0].TripDate:ddd d MMM}" : $"{created[0].TripDate:d MMM} to {created[^1].TripDate:d MMM}";
        await NotificationService.QueueForRoleAsync(db, PortalRoles.Admin, NotificationKinds.Trip, "Trips waiting for approval",
            $"{driver.FullName} requested {created.Count} {(created.Count == 1 ? "trip" : "trips")} on {schedule.RouteName}, {span}, " +
            $"leaving at {schedule.DepartureTime:HH\\:mm}.", "/admin/trips");
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return new(created.Count, skipped, []);
    }

    /// <summary>Removes one of the driver's own trips that is waiting or was not approved.</summary>
    public async Task<IReadOnlyList<string>> WithdrawAsync(int id)
    {
        var user = await access.RequireRoleAsync(PortalRoles.Driver);
        await using var db = await contexts.CreateDbContextAsync();
        var deleted = await db.Trips.Where(trip => trip.Id == id && trip.Approval != ApprovalStatus.Approved &&
            trip.Driver.UserId == user && trip.Driver.IsActive).ExecuteDeleteAsync();
        return deleted == 1 ? [] : ["Only your own trips that are waiting or were not approved can be withdrawn."];
    }

    /// <summary>Cancels one of the driver's own approved trips before it starts, and tells its riders and the office.</summary>
    public async Task<IReadOnlyList<string>> CancelAsync(int id)
    {
        var user = await access.RequireRoleAsync(PortalRoles.Driver);
        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var updated = await db.Trips.Where(trip => trip.Id == id && trip.Status == TripStatus.Scheduled &&
                trip.Approval == ApprovalStatus.Approved && trip.Driver.UserId == user && trip.Driver.IsActive)
            .ExecuteUpdateAsync(update => update.SetProperty(trip => trip.Status, TripStatus.Cancelled));
        if (updated != 1) return ["Only your own approved trips that have not started can be cancelled."];

        var cancelled = await db.Trips.Where(trip => trip.Id == id)
            .Select(trip => new { trip.RouteId, Route = trip.Route.RouteName, Driver = trip.Driver.User.FullName, trip.TripDate, trip.StartTime })
            .SingleAsync();
        var body = $"The {cancelled.Route} trip on {cancelled.TripDate:ddd d MMM} at {cancelled.StartTime:HH\\:mm} was cancelled.";
        await NotificationService.QueueForRouteStudentsAsync(db, cancelled.RouteId, NotificationKinds.Trip, "Trip cancelled", body, "/student/trips");
        await NotificationService.QueueForRoleAsync(db, PortalRoles.Admin, NotificationKinds.Trip, "Trip cancelled by its driver",
            $"{cancelled.Driver} cancelled the {cancelled.Route} trip on {cancelled.TripDate:ddd d MMM} at {cancelled.StartTime:HH\\:mm}.", "/admin/trips");
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return [];
    }

    /// <summary>Approves a waiting trip while its route, schedule, bus and driver are all in service.</summary>
    public Task<IReadOnlyList<string>> ApproveAsync(int id) => ReviewAsync(id, async (db, trip) =>
    {
        if (trip.Approval != ApprovalStatus.Pending || trip.Status != TripStatus.Scheduled) return ["Only a trip waiting for approval can be approved."];
        if (trip.TripDate < Today) return ["This trip's date has passed. Disapprove or delete it instead."];
        if (!await db.Routes.AnyAsync(route => route.Id == trip.RouteId && route.IsActive) ||
            (trip.ScheduleId is int scheduleId && !await db.Schedules.AnyAsync(schedule => schedule.Id == scheduleId && schedule.IsActive)) ||
            !await db.Buses.AnyAsync(bus => bus.Id == trip.BusId && bus.Status == BusStatus.Active) ||
            !await db.Drivers.AnyAsync(driver => driver.Id == trip.DriverId && driver.IsActive && driver.User.IsActive))
        {
            return ["The trip's route, schedule, bus or driver is no longer in service."];
        }

        trip.Approval = ApprovalStatus.Approved;
        trip.ReviewNote = null;
        var route = await db.Routes.Where(record => record.Id == trip.RouteId).Select(record => record.RouteName).SingleAsync();
        await NotificationService.QueueForRouteStudentsAsync(db, trip.RouteId, NotificationKinds.Trip, "New trip on your route",
            $"{route} runs on {When(trip)}.", "/student/trips");
        return [];
    }, "Trip approved", trip => $"Your trip on {When(trip)} is approved.");

    /// <summary>Sends a trip back to its driver before it starts; riders of an approved trip are told it will not run.</summary>
    public Task<IReadOnlyList<string>> DisapproveAsync(int id, string? note) => ReviewAsync(id, async (db, trip) =>
    {
        if (trip.Status != TripStatus.Scheduled || trip.Approval is not (ApprovalStatus.Pending or ApprovalStatus.Approved))
        {
            return ["Only a trip that has not started can be disapproved."];
        }

        if (trip.Approval == ApprovalStatus.Approved)
        {
            var route = await db.Routes.Where(record => record.Id == trip.RouteId).Select(record => record.RouteName).SingleAsync();
            await NotificationService.QueueForRouteStudentsAsync(db, trip.RouteId, NotificationKinds.Trip, "Trip cancelled",
                $"The {route} trip on {When(trip)} will not run.", "/student/trips");
        }

        trip.Approval = ApprovalStatus.Rejected;
        trip.ReviewNote = ReviewText.Note(note);
        return [];
    }, "Trip not approved", trip => ReviewText.Rejected($"Your trip on {When(trip)} was not approved", trip.ReviewNote,
        "You can withdraw it and request another."));

    /// <summary>Deletes a trip that never started, so it has no boarding list or attendance.</summary>
    public async Task<IReadOnlyList<string>> DeleteAsync(int id)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await TransportLocks.TripAsync(db, id);
        var trip = await db.Trips.Include(record => record.Driver).SingleOrDefaultAsync(record => record.Id == id);
        if (trip is null) return ["The trip was not found."];
        if (trip.Status is TripStatus.InProgress or TripStatus.Completed ||
            await db.TripStudents.AnyAsync(entry => entry.TripId == id) || await db.Attendance.AnyAsync(record => record.TripId == id))
        {
            return ["This trip has a boarding list and attendance, so it cannot be deleted."];
        }

        if (trip.Approval == ApprovalStatus.Approved && trip.Status == TripStatus.Scheduled)
        {
            var route = await db.Routes.Where(record => record.Id == trip.RouteId).Select(record => record.RouteName).SingleAsync();
            await NotificationService.QueueForRouteStudentsAsync(db, trip.RouteId, NotificationKinds.Trip, "Trip cancelled",
                $"The {route} trip on {When(trip)} will not run.", "/student/trips");
        }

        await NotificationService.QueueAsync(db, [trip.Driver.UserId], NotificationKinds.Trip, "Trip removed",
            $"The transport office removed your trip on {When(trip)}.", "/driver/trips");
        db.Trips.Remove(trip);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return [];
    }

    public Task<IReadOnlyList<string>> StartAsync(int id) =>
        TransitionForDriverAsync(id, TripStatus.Scheduled, TripStatus.InProgress);

    public Task<IReadOnlyList<string>> CompleteAsync(int id) =>
        TransitionForDriverAsync(id, TripStatus.InProgress, TripStatus.Completed);

    private async Task<IReadOnlyList<string>> TransitionForDriverAsync(int id, TripStatus expected, TripStatus next)
    {
        var user = await access.RequireRoleAsync(PortalRoles.Driver);
        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        try
        {
            var updated = await db.Trips.Where(trip => trip.Id == id && trip.Status == expected && trip.Approval == ApprovalStatus.Approved &&
                trip.Driver.UserId == user && trip.Driver.IsActive)
                .ExecuteUpdateAsync(update => update.SetProperty(trip => trip.Status, next));
            if (updated != 1) return ["This trip is unavailable for that action."];
            if (next == TripStatus.InProgress)
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO tracksure."TripStudents" ("TripId", "StudentId")
                    SELECT trip."Id", student."Id"
                    FROM tracksure."Trips" trip
                    JOIN tracksure."Students" student ON student."RouteId" = trip."RouteId"
                    JOIN tracksure."AspNetUsers" account ON account."Id" = student."UserId"
                    WHERE trip."Id" = {id} AND account."IsActive"
                    """);
            }

            var moved = await db.Trips.Where(trip => trip.Id == id)
                .Select(trip => new { Route = trip.Route.RouteName, trip.StartTime }).SingleAsync();
            var riders = await db.TripStudents.Where(entry => entry.TripId == id).Select(entry => entry.Student.UserId).ToListAsync();
            await NotificationService.QueueAsync(db, riders, NotificationKinds.Trip,
                next == TripStatus.InProgress ? "Your bus is on the way" : "Trip completed",
                next == TripStatus.InProgress
                    ? $"The {moved.StartTime:HH\\:mm} {moved.Route} trip has started."
                    : $"The {moved.StartTime:HH\\:mm} {moved.Route} trip has finished.",
                "/student");
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return [];
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return ["Finish the ongoing trip for this driver or bus before starting another."];
        }
    }

    private async Task<IReadOnlyList<string>> ReviewAsync(int id, Func<ApplicationDbContext, Trip, Task<IReadOnlyList<string>>> decide,
        string title, Func<Trip, string> message)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await TransportLocks.TripAsync(db, id);
        var trip = await db.Trips.Include(record => record.Driver).SingleOrDefaultAsync(record => record.Id == id);
        if (trip is null) return ["The trip was not found."];
        var errors = await decide(db, trip);
        if (errors.Count > 0) return errors;

        trip.ReviewedAt = DateTimeOffset.UtcNow;
        await NotificationService.QueueAsync(db, [trip.Driver.UserId], NotificationKinds.Trip, title, message(trip), "/driver/trips");
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return [];
    }

    private DateOnly Today => DateOnly.FromDateTime(clock.Now.DateTime);

    private static string When(Trip trip) => $"{trip.TripDate:ddd d MMM} from {trip.StartTime:HH\\:mm} to {trip.EndTime:HH\\:mm}";

    /// <summary>The operating-day flag for a date, with Monday as the lowest bit.</summary>
    public static OperatingDays DayOf(DateOnly date) => (OperatingDays)(1 << (((int)date.DayOfWeek + 6) % 7));

    internal static IQueryable<TripRow> ProjectRows(IQueryable<Trip> trips) =>
        trips.Select(trip => new TripRow(trip.Id, trip.RouteId, trip.Route.RouteName, trip.BusId, trip.Bus.RegistrationNumber,
            trip.DriverId, trip.Driver.User.FullName, trip.ScheduleId, trip.TripDate, trip.StartTime, trip.EndTime, trip.Status)
        {
            Approval = trip.Approval, ReviewNote = trip.ReviewNote
        });
}

public sealed record TripRow(int Id, int RouteId, string Route, int BusId, string Bus, int DriverId, string Driver,
    int? ScheduleId, DateOnly Date, TimeOnly Start, TimeOnly End, TripStatus Status)
{
    public ApprovalStatus Approval { get; init; } = ApprovalStatus.Approved;
    public string? ReviewNote { get; init; }
}

public sealed record TripScheduleOption(int Id, TripDirection Direction, TimeOnly Start, TimeOnly End, OperatingDays Days)
{
    public string Label => $"{(Direction == TripDirection.ToCampus ? "Morning, home to campus" : "Evening, campus to home")}: " +
        $"{Start:HH\\:mm} to {End:HH\\:mm}, {RouteTimetable.Days(Days)}";
}

public sealed record DriverTripOptions(bool HasRoute, bool RouteApproved, string? Bus, bool BusActive,
    IReadOnlyList<TripScheduleOption> Schedules, DateOnly Today)
{
    public bool CanRequest => RouteApproved && BusActive && Schedules.Count > 0;
}

public sealed record TripRequestResult(int Created, IReadOnlyList<DateOnly> Skipped, IReadOnlyList<string> Errors);
