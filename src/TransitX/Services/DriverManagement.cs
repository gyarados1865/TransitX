using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;
using TransitX.ViewModels;

namespace TransitX.Services;

public sealed class DriverManagement(
    PortalAccess access, IDbContextFactory<ApplicationDbContext> contexts, IServiceScopeFactory scopes)
{
    public async Task<TablePage<DriverRow>> ListAsync(string? search, bool? active, int page)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        var drivers = db.Drivers.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = TableQueries.ContainsPattern(search);
            drivers = drivers.Where(driver => EF.Functions.ILike(driver.LicenseNumber, pattern) ||
                EF.Functions.ILike(driver.User.FullName, pattern) || EF.Functions.ILike(driver.User.Email!, pattern));
        }
        if (active is bool filter)
        {
            drivers = drivers.Where(driver => (driver.IsActive && driver.User.IsActive) == filter);
        }

        return await drivers.OrderBy(driver => driver.User.FullName).ThenBy(driver => driver.Id)
            .Select(driver => new DriverRow(driver.Id, driver.User.FullName, driver.User.Email!, driver.LicenseNumber,
                driver.IsActive && driver.User.IsActive)
            {
                Bus = driver.Bus == null ? null : driver.Bus.RegistrationNumber,
                Route = driver.Route == null ? null : driver.Route.RouteName,
                RouteApproval = driver.Route == null ? null : driver.Route.Approval
            }).GetPageAsync(page);
    }

    public async Task<DriverInput?> FindAsync(int id)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        return await db.Drivers.AsNoTracking().Where(driver => driver.Id == id)
            .Select(driver => new DriverInput
            {
                Id = driver.Id,
                FullName = driver.User.FullName,
                Email = driver.User.Email!,
                Phone = driver.User.PhoneNumber,
                LicenseNumber = driver.LicenseNumber,
                BusId = driver.BusId ?? 0
            }).SingleOrDefaultAsync();
    }

    /// <summary>Buses the driver could be given: free buses in service and the driver's own.</summary>
    public async Task<IReadOnlyList<BusChoice>> ListBusesAsync(int driverId)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        return await db.Buses.AsNoTracking()
            .Where(bus => db.Drivers.Any(driver => driver.Id == driverId && driver.BusId == bus.Id) ||
                (bus.Status == BusStatus.Active && !db.Drivers.Any(driver => driver.BusId == bus.Id)))
            .OrderBy(bus => bus.RegistrationNumber)
            .Select(bus => new BusChoice(bus.Id, bus.RegistrationNumber, bus.Status == BusStatus.Active)).ToListAsync();
    }

    public async Task<IReadOnlyList<string>> UpdateAsync(DriverInput input)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        var errors = InputValidation.GetErrors(input);
        if (errors.Count > 0) return errors;

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await TransportLocks.DriverAsync(db, input.Id);
        var driver = await db.Drivers.Include(record => record.User).SingleOrDefaultAsync(record => record.Id == input.Id);
        if (driver is null) return ["The driver record could not be found."];
        var busId = input.BusId == 0 ? (int?)null : input.BusId;
        if (busId != driver.BusId)
        {
            if (await HasUpcomingTripsAsync(db, driver.Id))
            {
                return ["This driver has upcoming trips on their current bus. Disapprove or delete them before changing the bus."];
            }

            if (busId is int chosen)
            {
                await TransportLocks.BusAsync(db, chosen);
                var bus = await db.Buses.Where(record => record.Id == chosen && record.Status == BusStatus.Active &&
                    !db.Drivers.Any(other => other.BusId == record.Id)).Select(record => record.RegistrationNumber).SingleOrDefaultAsync();
                if (bus is null) return ["Choose a free bus that is in service."];
                await NotificationService.QueueAsync(db, [driver.UserId], NotificationKinds.Account, "Bus assigned",
                    $"You now drive {bus}. Your trips use this bus.", "/driver");
            }
        }

        driver.BusId = busId;
        driver.LicenseNumber = input.LicenseNumber.Trim().ToUpperInvariant();
        driver.User.FullName = input.FullName.Trim();
        driver.User.PhoneNumber = input.Phone;
        var email = input.Email.Trim();
        var emailChanged = !string.Equals(driver.User.Email, email, StringComparison.OrdinalIgnoreCase);
        driver.User.Email = email;
        driver.User.UserName = email;
        try
        {
            var result = emailChanged ? await users.UpdateSecurityStampAsync(driver.User) : await users.UpdateAsync(driver.User);
            if (!result.Succeeded) return result.Errors.Select(error => error.Description).ToArray();
            // A bus the driver gave up goes to a driver who is waiting for one, other than this driver.
            await BusAssignment.AssignWaitingDriversAsync(db, except: busId is null ? driver.Id : null);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return [];
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return ["That license number, email or bus is already in use."];
        }
    }

    /// <summary>
    /// Disapproves (deactivates) or approves again (reactivates) a driver. A disapproved driver gives up their bus; one
    /// approved again is given a free bus.
    /// </summary>
    public async Task<IReadOnlyList<string>> SetActiveAsync(int id, bool active)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await TransportLocks.DriverAsync(db, id);
        var driver = await db.Drivers.Include(record => record.User).SingleOrDefaultAsync(record => record.Id == id);
        if (driver is null) return ["The driver record could not be found."];
        if (driver.IsActive == active && driver.User.IsActive == active) return [];
        if (!active && await HasUpcomingTripsAsync(db, id))
        {
            return ["Disapprove or delete this driver's upcoming trips and let ongoing trips finish before disapproving them."];
        }

        driver.IsActive = active;
        driver.User.IsActive = active;
        if (!active) driver.BusId = null;
        var result = await users.UpdateSecurityStampAsync(driver.User);
        if (!result.Succeeded) return result.Errors.Select(error => error.Description).ToArray();
        await BusAssignment.AssignWaitingDriversAsync(db);
        if (active && await db.Drivers.Where(record => record.Id == id).Select(record => record.BusId).SingleAsync() is null)
        {
            await BusAssignment.WarnNoBusAsync(db, driver.User.FullName);
        }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return [];
    }

    /// <summary>
    /// Deletes a driver who has never run a trip, with their trip requests, and their route when no student rides it. A driver
    /// with trip history is disapproved instead, so attendance records keep their trip and driver.
    /// </summary>
    public async Task<IReadOnlyList<string>> DeleteAsync(int id)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await TransportLocks.DriverAsync(db, id);
        var driver = await db.Drivers.Include(record => record.User).SingleOrDefaultAsync(record => record.Id == id);
        if (driver is null) return ["The driver record could not be found."];
        if (await db.Trips.AnyAsync(trip => trip.DriverId == id && trip.Status != TripStatus.Scheduled && trip.Status != TripStatus.Cancelled))
        {
            return ["This driver has run trips, so their history is kept. Disapprove the driver instead."];
        }

        if (await db.Trips.AnyAsync(trip => trip.DriverId == id && trip.Status == TripStatus.Scheduled && trip.Approval == ApprovalStatus.Approved))
        {
            return ["This driver has approved upcoming trips. Disapprove or delete them first."];
        }

        if (driver.RouteId is int routeId)
        {
            await TransportLocks.RouteAsync(db, routeId);
            var riders = await db.Students.CountAsync(student => student.RouteId == routeId);
            if (riders > 0)
            {
                return [$"{riders} {(riders == 1 ? "student rides" : "students ride")} this driver's route. Move them to another route first."];
            }
        }

        await db.Trips.Where(trip => trip.DriverId == id).ExecuteDeleteAsync();
        if (driver.RouteId is int ownRoute)
        {
            driver.RouteId = null;
            await db.SaveChangesAsync();
            await db.Schedules.Where(schedule => schedule.RouteId == ownRoute).ExecuteDeleteAsync();
            await db.RouteStops.Where(stop => stop.RouteId == ownRoute).ExecuteDeleteAsync();
            await db.Routes.Where(route => route.Id == ownRoute).ExecuteDeleteAsync();
        }

        var user = driver.User;
        db.Drivers.Remove(driver);
        await db.RegistrationRequests.Where(request => request.UserId == user.Id).ExecuteDeleteAsync();
        await db.SaveChangesAsync();
        var removed = await users.DeleteAsync(user);
        if (!removed.Succeeded) return removed.Errors.Select(error => error.Description).ToArray();
        await BusAssignment.AssignWaitingDriversAsync(db);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return [];
    }

    private static Task<bool> HasUpcomingTripsAsync(ApplicationDbContext db, int driverId) =>
        db.Trips.AnyAsync(trip => trip.DriverId == driverId && trip.Approval != ApprovalStatus.Rejected &&
            (trip.Status == TripStatus.Scheduled || trip.Status == TripStatus.InProgress));
}

public sealed record DriverRow(int Id, string Name, string Email, string LicenseNumber, bool IsActive)
{
    public string? Bus { get; init; }
    public string? Route { get; init; }
    public ApprovalStatus? RouteApproval { get; init; }
}

public sealed record BusChoice(int Id, string Registration, bool InService);
