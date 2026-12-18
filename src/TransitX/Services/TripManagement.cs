using Microsoft.EntityFrameworkCore;
using Npgsql;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;
using TransitX.ViewModels;

namespace TransitX.Services;

public sealed class TripManagement(PortalAccess access, IDbContextFactory<ApplicationDbContext> contexts)
{
    public async Task<TablePage<TripRow>> ListForAdminAsync(string? search, TripStatus? status, int page)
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

        return await ReadPageAsync(trips, status, page);
    }

    public async Task<TablePage<TripRow>> ListForDriverAsync(TripStatus? status, int page)
    {
        var user = await access.RequireRoleAsync(PortalRoles.Driver);
        await using var db = await contexts.CreateDbContextAsync();
        var trips = db.Trips.AsNoTracking().Where(trip => trip.Driver.UserId == user && trip.Driver.IsActive);
        return await ReadPageAsync(trips, status, page);
    }

    public async Task<TripOptions> GetOptionsAsync()
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        var routes = await db.Routes.Where(route => route.IsActive).OrderBy(route => route.RouteName)
            .Select(route => new TripOption(route.Id, route.RouteName)).ToListAsync();
        var buses = await db.Buses.Where(bus => bus.Status == BusStatus.Active).OrderBy(bus => bus.RegistrationNumber)
            .Select(bus => new TripOption(bus.Id, bus.RegistrationNumber)).ToListAsync();
        var drivers = await db.Drivers.Where(driver => driver.IsActive && driver.User.IsActive).OrderBy(driver => driver.User.FullName)
            .Select(driver => new TripOption(driver.Id, driver.User.FullName + " (" + driver.LicenseNumber + ")")).ToListAsync();
        var schedules = await db.Schedules.Where(schedule => schedule.IsActive && schedule.Route.IsActive)
            .OrderBy(schedule => schedule.DepartureTime)
            .Select(schedule => new TripScheduleOption(schedule.Id, schedule.RouteId, schedule.DepartureTime,
                schedule.ExpectedArrivalTime, schedule.OperatingDays)).ToListAsync();
        return new(routes, buses, drivers, schedules);
    }

    public async Task<IReadOnlyList<string>> SaveAsync(TripInput input)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        var errors = InputValidation.GetErrors(input);
        if (errors.Count > 0) return errors;
        if (input.Start == input.End) return ["Departure and arrival must differ."];

        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await TransportLocks.BusAsync(db, input.BusId);
        await TransportLocks.DriverAsync(db, input.DriverId);
        await TransportLocks.RouteAsync(db, input.RouteId);

        if (!await db.Buses.AnyAsync(bus => bus.Id == input.BusId && bus.Status == BusStatus.Active) ||
            !await db.Drivers.AnyAsync(driver => driver.Id == input.DriverId && driver.IsActive && driver.User.IsActive) ||
            !await db.Routes.AnyAsync(route => route.Id == input.RouteId && route.IsActive))
        {
            return ["Choose an active bus, driver and route."];
        }

        if (input.ScheduleId is int scheduleId)
        {
            await TransportLocks.ScheduleAsync(db, scheduleId);
            var schedule = await db.Schedules.FindAsync(scheduleId);
            var operationDay = (OperatingDays)(1 << (((int)input.Date!.Value.DayOfWeek + 6) % 7));
            if (schedule is null || !schedule.IsActive || schedule.RouteId != input.RouteId ||
                !schedule.OperatingDays.HasFlag(operationDay))
            {
                return ["Choose a schedule that operates on this route and trip date."];
            }
        }

        Trip? trip;
        if (input.Id == 0)
        {
            trip = new Trip();
            db.Trips.Add(trip);
        }
        else
        {
            await TransportLocks.TripAsync(db, input.Id);
            trip = await db.Trips.FindAsync(input.Id);
            if (trip is not { Status: TripStatus.Scheduled }) return ["Only scheduled trips can be edited."];
        }

        trip.BusId = input.BusId;
        trip.DriverId = input.DriverId;
        trip.RouteId = input.RouteId;
        trip.ScheduleId = input.ScheduleId;
        trip.TripDate = input.Date!.Value;
        trip.StartTime = input.Start;
        trip.EndTime = input.End;
        trip.Approval = ApprovalStatus.Approved;
        var driverUser = await db.Drivers.Where(driver => driver.Id == input.DriverId).Select(driver => driver.UserId).SingleAsync();
        var routeName = await db.Routes.Where(route => route.Id == input.RouteId).Select(route => route.RouteName).SingleAsync();
        var when = $"{input.Date!.Value:ddd d MMM} from {input.Start:HH\\:mm} to {input.End:HH\\:mm}";
        await NotificationService.QueueAsync(db, [driverUser], NotificationKinds.Trip,
            input.Id == 0 ? "New trip assigned" : "Trip details updated", $"{routeName} on {when}.", "/driver/trips");
        await NotificationService.QueueForRouteStudentsAsync(db, input.RouteId, NotificationKinds.Trip,
            input.Id == 0 ? "New trip on your route" : "Trip time changed", $"{routeName} runs on {when}.", "/student");
        try
        {
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return [];
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.ExclusionViolation } postgres)
        {
            return postgres.ConstraintName == "EX_Trips_BusAssignment"
                ? ["This bus already has a trip during that time."]
                : ["This driver already has a trip during that time."];
        }
    }

    public async Task<IReadOnlyList<string>> CancelAsync(int id)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var updated = await db.Trips.Where(trip => trip.Id == id &&
            (trip.Status == TripStatus.Scheduled || trip.Status == TripStatus.InProgress))
            .ExecuteUpdateAsync(update => update.SetProperty(trip => trip.Status, TripStatus.Cancelled));
        if (updated != 1) return ["Only scheduled or ongoing trips can be cancelled."];

        var cancelled = await db.Trips.Where(trip => trip.Id == id)
            .Select(trip => new { trip.RouteId, Route = trip.Route.RouteName, DriverUser = trip.Driver.UserId, trip.TripDate, trip.StartTime })
            .SingleAsync();
        var body = $"The {cancelled.Route} trip on {cancelled.TripDate:ddd d MMM} at {cancelled.StartTime:HH\\:mm} was cancelled.";
        await NotificationService.QueueAsync(db, [cancelled.DriverUser], NotificationKinds.Trip, "Trip cancelled", body, "/driver/trips");
        await NotificationService.QueueForRouteStudentsAsync(db, cancelled.RouteId, NotificationKinds.Trip, "Trip cancelled", body, "/student");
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
            var updated = await db.Trips.Where(trip => trip.Id == id && trip.Status == expected &&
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

    private static Task<TablePage<TripRow>> ReadPageAsync(IQueryable<Trip> trips, TripStatus? status, int page)
    {
        if (status is TripStatus filter) trips = trips.Where(trip => trip.Status == filter);
        return ProjectRows(trips.OrderByDescending(trip => trip.TripDate).ThenByDescending(trip => trip.StartTime)
            .ThenByDescending(trip => trip.Id)).GetPageAsync(page);
    }

    internal static IQueryable<TripRow> ProjectRows(IQueryable<Trip> trips) =>
        trips.Select(trip => new TripRow(trip.Id, trip.RouteId, trip.Route.RouteName, trip.BusId, trip.Bus.RegistrationNumber,
            trip.DriverId, trip.Driver.User.FullName, trip.ScheduleId, trip.TripDate, trip.StartTime, trip.EndTime, trip.Status));
}

public sealed record TripRow(int Id, int RouteId, string Route, int BusId, string Bus, int DriverId, string Driver,
    int? ScheduleId, DateOnly Date, TimeOnly Start, TimeOnly End, TripStatus Status);

public sealed record TripOption(int Id, string Label);
public sealed record TripScheduleOption(int Id, int RouteId, TimeOnly Start, TimeOnly End, OperatingDays Days);
public sealed record TripOptions(IReadOnlyList<TripOption> Routes, IReadOnlyList<TripOption> Buses,
    IReadOnlyList<TripOption> Drivers, IReadOnlyList<TripScheduleOption> Schedules);
