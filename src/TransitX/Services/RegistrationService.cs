using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;
using TransitX.ViewModels;

namespace TransitX.Services;

public sealed class RegistrationService(PortalAccess access, IServiceScopeFactory scopes, IOptions<CampusOptions> campus)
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

        var isStudent = role == PortalRoles.Student;
        if (isStudent)
        {
            if (input.HomeLatitude is not double latitude || input.HomeLongitude is not double longitude)
            {
                return ["Pin your home on the map so we can find your nearest stop."];
            }

            var placed = RouteMapService.CheckPoint(campus.Value, latitude, longitude);
            if (placed.Count > 0) return placed;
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
                Semester = isStudent ? input.Semester : null,
                HomeLatitude = isStudent ? Math.Round(input.HomeLatitude!.Value, 6) : null,
                HomeLongitude = isStudent ? Math.Round(input.HomeLongitude!.Value, 6) : null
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
                row.User.PhoneNumber, row.Identifier, row.Department, row.Semester, row.SubmittedAt)
            {
                HasHome = row.HomeLatitude != null
            })
            .GetPageAsync(page);
    }

    /// <summary>The stop a student applicant would be given now: the nearest placed stop on a route in service.</summary>
    public async Task<StopMatch?> PreviewStopAsync(int id)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var home = await db.RegistrationRequests.AsNoTracking().Where(row => row.Id == id && row.HomeLatitude != null)
            .Select(row => new { Latitude = row.HomeLatitude!.Value, Longitude = row.HomeLongitude!.Value }).SingleOrDefaultAsync();
        return home is null ? null : await RouteMapService.NearestServedStopAsync(db, home.Latitude, home.Longitude);
    }

    /// <summary>
    /// Approves an applicant. A student with a home pin is put on the route of their nearest stop; the route is needed only
    /// for an older request made before signup asked for a home.
    /// </summary>
    public Task<ApprovalResult> ApproveAsync(int id, int routeId = 0) => ReviewAsync(id, routeId, approve: true);

    public async Task<IReadOnlyList<string>> DeclineAsync(int id) => (await ReviewAsync(id, 0, approve: false)).Errors;

    private async Task<ApprovalResult> ReviewAsync(int id, int routeId, bool approve)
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
            return Fail("This request has already been reviewed or removed.");
        }

        if (!approve)
        {
            var pendingUser = request.User;
            db.RegistrationRequests.Remove(request);
            await db.SaveChangesAsync();
            var removed = await users.DeleteAsync(pendingUser);
            if (!removed.Succeeded) return new(removed.Errors.Select(error => error.Description).ToArray(), null);
            await transaction.CommitAsync();
            return new([], null);
        }

        StopMatch? stop = null;
        if (request.Role == PortalRoles.Student)
        {
            if (request.HomeLatitude is double latitude && request.HomeLongitude is double longitude)
            {
                stop = await RouteMapService.NearestServedStopAsync(db, latitude, longitude);
                if (stop is null) return Fail("No route in service has stops yet. Approve the student once a route is in service.");
                routeId = stop.RouteId;
            }

            if (routeId < 1) return Fail("Assign an active route before approving the student.");
            await TransportLocks.RouteAsync(db, routeId);
            if (!await db.Routes.AnyAsync(route => route.Id == routeId && route.IsActive))
            {
                return Fail("Assign an active route before approving the student.");
            }
        }

        try
        {
            request.User.IsActive = true;
            var assigned = await users.AddToRoleAsync(request.User, request.Role);
            if (!assigned.Succeeded) return new(assigned.Errors.Select(error => error.Description).ToArray(), null);

            var isDriver = request.Role == PortalRoles.Driver;
            string welcome;
            string? warning = null;
            if (isDriver)
            {
                var driver = AccountProvisioning.AddDriverProfile(db, request.UserId, request.Identifier);
                await db.SaveChangesAsync();
                var bus = await BusAssignment.AssignAsync(db, driver.Id);
                if (bus is null)
                {
                    warning = BusAssignment.NoBusWarning(request.User.FullName);
                    await BusAssignment.WarnNoBusAsync(db, request.User.FullName);
                }

                welcome = (bus is null
                    ? "Your driver account was approved. No bus is free yet, and you are given one as soon as one is. "
                    : $"Your driver account was approved and you drive {bus}. ") +
                    "The transport office assigns your route, schedules and trips, and you see them in your portal.";
            }
            else
            {
                var student = AccountProvisioning.AddStudentProfile(db, request.UserId, request.Identifier,
                    request.Department!, request.Semester!.Value, routeId);
                if (stop is not null)
                {
                    student.HomeLatitude = request.HomeLatitude;
                    student.HomeLongitude = request.HomeLongitude;
                    student.StopId = stop.StopId;
                    welcome = $"Your student account was approved. You ride {stop.Route} from {stop.Stop}, {stop.Walk} from your home. " +
                        "Open My route for pickup times.";
                }
                else
                {
                    welcome = "Your student account was approved. Pin your home on My route to get your nearest stop.";
                }
            }

            await NotificationService.QueueAsync(db, [request.UserId], NotificationKinds.Account, "Welcome to TransitX", welcome,
                isDriver ? "/driver/route" : "/student");
            request.ApprovedAt = DateTimeOffset.UtcNow;
            request.ApprovedByUserId = reviewer;
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return new([], warning);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Fail("That registration or license number is already assigned to an account.");
        }
    }

    private static ApprovalResult Fail(string error) => new([error], null);
}

public sealed record PendingRegistration(int Id, string Role, string Name, string Email, string? Phone,
    string Identifier, string? Department, int? Semester, DateTimeOffset SubmittedAt)
{
    /// <summary>False only for student requests made before signup asked for a home pin.</summary>
    public bool HasHome { get; init; }
}

/// <summary>The outcome of approving a signup: errors when it failed, and a warning for the office when it worked but needs attention.</summary>
public sealed record ApprovalResult(IReadOnlyList<string> Errors, string? Warning);
