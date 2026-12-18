using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;
using TransitX.ViewModels;

namespace TransitX.Services;

public sealed class RegistrationService(PortalAccess access, IServiceScopeFactory scopes)
{
    public async Task<IReadOnlyList<string>> SubmitAsync(string role, RegistrationInput input)
    {
        var errors = InputValidation.GetErrors(input);
        if (errors.Count != 0) return errors;
        if (!input.HasProfileFor(role))
        {
            return role == PortalRoles.Student
                ? ["Enter your registration number, department and a positive semester."]
                : ["Enter a driver license number on the Driver portal."];
        }

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        await using var transaction = await db.Database.BeginTransactionAsync();

        var email = input.Email.Trim();
        var user = new ApplicationUser
        {
            FullName = input.FullName.Trim(), UserName = email, Email = email, PhoneNumber = input.Phone, IsActive = false
        };
        var isStudent = role == PortalRoles.Student;

        try
        {
            var created = await users.CreateAsync(user, input.Password);
            if (!created.Succeeded)
            {
                // Return the same completion state for a duplicate email as for a new request.
                return created.Errors
                    .Where(error => error.Code is not ("DuplicateEmail" or "DuplicateUserName"))
                    .Select(error => error.Description).ToArray();
            }

            db.RegistrationRequests.Add(new RegistrationRequest
            {
                UserId = user.Id,
                Role = role,
                Identifier = (isStudent ? input.RegistrationNumber! : input.LicenseNumber!).Trim().ToUpperInvariant(),
                Department = isStudent ? input.Department!.Trim() : null,
                Semester = isStudent ? input.Semester : null
            });
            var roleName = role.ToLowerInvariant();
            await NotificationService.QueueForRoleAsync(db, PortalRoles.Admin, NotificationKinds.Account,
                $"New {roleName} signup", $"{user.FullName} applied for a {roleName} account.", "/admin/registrations");
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return [];
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "UserNameIndex" })
        {
            return [];
        }
    }

    public async Task<TablePage<PendingRegistration>> ListPendingAsync(int page)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.RegistrationRequests.AsNoTracking().Where(row => row.ApprovedAt == null)
            .OrderBy(row => row.SubmittedAt).ThenBy(row => row.Id)
            .Select(row => new PendingRegistration(row.Id, row.Role, row.User.FullName, row.User.Email!,
                row.User.PhoneNumber, row.Identifier, row.Department, row.Semester, row.SubmittedAt))
            .GetPageAsync(page);
    }

    public Task<IReadOnlyList<string>> ApproveAsync(int id, int routeId) => ReviewAsync(id, routeId, approve: true);

    public Task<IReadOnlyList<string>> DeclineAsync(int id) => ReviewAsync(id, 0, approve: false);

    private async Task<IReadOnlyList<string>> ReviewAsync(int id, int routeId, bool approve)
    {
        var reviewer = await access.RequireRoleAsync(PortalRoles.Admin);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        await using var transaction = await db.Database.BeginTransactionAsync();

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT "Id" FROM tracksure."RegistrationRequests" WHERE "Id" = {id} FOR UPDATE
            """);
        var request = await db.RegistrationRequests.Include(row => row.User).SingleOrDefaultAsync(row => row.Id == id);
        if (request is null || request.ApprovedAt is not null || request.User.IsActive)
        {
            return ["This request has already been reviewed or removed."];
        }

        if (!approve)
        {
            var pendingUser = request.User;
            db.RegistrationRequests.Remove(request);
            await db.SaveChangesAsync();
            var removed = await users.DeleteAsync(pendingUser);
            if (!removed.Succeeded) return removed.Errors.Select(error => error.Description).ToArray();
            await transaction.CommitAsync();
            return [];
        }

        if (request.Role == PortalRoles.Student)
        {
            if (routeId < 1) return ["Assign an active route before approving the student."];
            await TransportLocks.RouteAsync(db, routeId);
            if (!await db.Routes.AnyAsync(route => route.Id == routeId && route.IsActive))
            {
                return ["Assign an active route before approving the student."];
            }
        }

        try
        {
            request.User.IsActive = true;
            var assigned = await users.AddToRoleAsync(request.User, request.Role);
            if (!assigned.Succeeded) return assigned.Errors.Select(error => error.Description).ToArray();

            var isDriver = request.Role == PortalRoles.Driver;
            string welcome;
            if (isDriver)
            {
                var driver = AccountProvisioning.AddDriverProfile(db, request.UserId, request.Identifier);
                await db.SaveChangesAsync();
                var bus = await BusAssignment.AssignAsync(db, driver.Id);
                welcome = (bus is null
                    ? "Your driver account was approved. No bus is free yet, and you are given one as soon as one is. "
                    : $"Your driver account was approved and you drive {bus}. ") +
                    "Plan your route from home to Air University on My route and send it for approval.";
            }
            else
            {
                AccountProvisioning.AddStudentProfile(db, request.UserId, request.Identifier,
                    request.Department!, request.Semester!.Value, routeId);
                welcome = "Your student account was approved. Pin your home on My route to get your nearest stop.";
            }

            await NotificationService.QueueAsync(db, [request.UserId], NotificationKinds.Account, "Welcome to TransitX", welcome,
                isDriver ? "/driver/route" : "/student");
            request.ApprovedAt = DateTimeOffset.UtcNow;
            request.ApprovedByUserId = reviewer;
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return [];
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return ["That registration or license number is already assigned to an account."];
        }
    }
}

public sealed record PendingRegistration(int Id, string Role, string Name, string Email, string? Phone,
    string Identifier, string? Department, int? Semester, DateTimeOffset SubmittedAt);
