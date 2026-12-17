using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TrackSure.AU.Authorization;
using TrackSure.AU.Data;
using TrackSure.AU.Models;
using TrackSure.AU.ViewModels;

namespace TrackSure.AU.Services;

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
                driver.IsActive && driver.User.IsActive)).GetPageAsync(page);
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
                LicenseNumber = driver.LicenseNumber
            }).SingleOrDefaultAsync();
    }

    public async Task<IReadOnlyList<string>> UpdateAsync(DriverInput input)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        var errors = InputValidation.GetErrors(input);
        if (errors.Count > 0) return errors;

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var driver = await db.Drivers.Include(record => record.User).SingleOrDefaultAsync(record => record.Id == input.Id);
        if (driver is null) return ["The driver record could not be found."];

        driver.LicenseNumber = input.LicenseNumber.Trim().ToUpperInvariant();
        driver.User.FullName = input.FullName.Trim();
        driver.User.PhoneNumber = string.IsNullOrWhiteSpace(input.Phone) ? null : input.Phone.Trim();
        var email = input.Email.Trim();
        var emailChanged = !string.Equals(driver.User.Email, email, StringComparison.OrdinalIgnoreCase);
        driver.User.Email = email;
        driver.User.UserName = email;
        try
        {
            var result = emailChanged ? await users.UpdateSecurityStampAsync(driver.User) : await users.UpdateAsync(driver.User);
            return result.Errors.Select(error => error.Description).ToArray();
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return ["That license number or email is already in use."];
        }
    }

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
        if (!active && await db.Trips.AnyAsync(trip => trip.DriverId == id &&
            (trip.Status == TripStatus.Scheduled || trip.Status == TripStatus.InProgress)))
        {
            return ["Reassign scheduled trips and finish ongoing trips before deactivating this driver."];
        }

        driver.IsActive = active;
        driver.User.IsActive = active;
        var result = await users.UpdateSecurityStampAsync(driver.User);
        if (result.Succeeded) await transaction.CommitAsync();
        return result.Errors.Select(error => error.Description).ToArray();
    }
}

public sealed record DriverRow(int Id, string Name, string Email, string LicenseNumber, bool IsActive);
