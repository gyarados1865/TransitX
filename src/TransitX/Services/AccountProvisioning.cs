using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;
using TransitX.ViewModels;

namespace TransitX.Services;

public sealed class AccountProvisioning(PortalAccess access, IServiceScopeFactory scopes)
{
    public async Task<IReadOnlyList<RouteOption>> GetRoutesAsync()
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Routes.AsNoTracking().Where(route => route.IsActive)
            .OrderBy(route => route.RouteName).Select(route => new RouteOption(route.Id, route.RouteName)).ToListAsync();
    }

    public async Task<IReadOnlyList<string>> CreateAsync(AccountInput input)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        var validation = new List<ValidationResult>();
        if (!Validator.TryValidateObject(input, new ValidationContext(input), validation, validateAllProperties: true))
        {
            return validation.Select(result => result.ErrorMessage ?? "Check the account details.").ToArray();
        }

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        await using var transaction = await db.Database.BeginTransactionAsync();

        if (input.Role == PortalRoles.Student && !await db.Routes.AnyAsync(route => route.Id == input.RouteId && route.IsActive))
        {
            return ["The selected route is no longer available."];
        }

        var email = input.Email.Trim();
        var user = new ApplicationUser
        {
            FullName = input.FullName.Trim(),
            UserName = email,
            Email = email,
            PhoneNumber = input.Phone
        };

        try
        {
            var created = await users.CreateAsync(user, input.Password);
            if (!created.Succeeded)
            {
                return created.Errors.Select(error => error.Description).ToArray();
            }

            var assigned = await users.AddToRoleAsync(user, input.Role);
            if (!assigned.Succeeded)
            {
                return assigned.Errors.Select(error => error.Description).ToArray();
            }

            if (input.Role == PortalRoles.Driver)
            {
                var driver = AddDriverProfile(db, user.Id, input.LicenseNumber!);
                await db.SaveChangesAsync();
                if (await BusAssignment.AssignAsync(db, driver.Id) is null) await BusAssignment.WarnNoBusAsync(db, user.FullName);
            }
            else
            {
                AddStudentProfile(db, user.Id, input.RegistrationNumber!, input.Department!, input.Semester, input.RouteId);
            }

            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return [];
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return ["An account already uses that email, license or registration number."];
        }
    }

    internal static Driver AddDriverProfile(ApplicationDbContext db, string userId, string licenseNumber) =>
        db.Drivers.Add(new Driver { UserId = userId, LicenseNumber = licenseNumber.Trim().ToUpperInvariant() }).Entity;

    internal static Student AddStudentProfile(ApplicationDbContext db, string userId, string registrationNumber,
        string department, int semester, int routeId) => db.Students.Add(new Student
    {
        UserId = userId,
        RegistrationNumber = registrationNumber.Trim().ToUpperInvariant(),
        Department = department.Trim(),
        Semester = semester,
        RouteId = routeId
    }).Entity;

    public sealed record RouteOption(int Id, string Name);
}
