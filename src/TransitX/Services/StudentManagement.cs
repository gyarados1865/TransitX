using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;
using TransitX.ViewModels;

namespace TransitX.Services;

public sealed class StudentManagement(
    PortalAccess access, IDbContextFactory<ApplicationDbContext> contexts, IServiceScopeFactory scopes)
{
    public async Task<TablePage<StudentRow>> ListAsync(string? search, string? department, int routeId, int page)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        var students = db.Students.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = TableQueries.ContainsPattern(search);
            students = students.Where(student => EF.Functions.ILike(student.RegistrationNumber, pattern) ||
                EF.Functions.ILike(student.User.FullName, pattern) || EF.Functions.ILike(student.User.Email!, pattern));
        }
        if (!string.IsNullOrWhiteSpace(department))
        {
            var pattern = TableQueries.ContainsPattern(department);
            students = students.Where(student => EF.Functions.ILike(student.Department, pattern));
        }
        if (routeId > 0)
        {
            students = students.Where(student => student.RouteId == routeId);
        }

        return await students.OrderBy(student => student.RegistrationNumber).ThenBy(student => student.Id)
            .Select(student => new StudentRow(student.Id, student.RegistrationNumber, student.User.FullName,
                student.Department, student.Semester, student.Route.RouteName, student.User.IsActive))
            .GetPageAsync(page);
    }

    public async Task<IReadOnlyList<RouteChoice>> ListRoutesAsync()
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        return await db.Routes.AsNoTracking().OrderBy(route => route.RouteName)
            .Select(route => new RouteChoice(route.Id, route.RouteName, route.IsActive)).ToListAsync();
    }

    public async Task<StudentInput?> FindAsync(int id)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        return await db.Students.AsNoTracking().Where(student => student.Id == id)
            .Select(student => new StudentInput
            {
                Id = student.Id,
                FullName = student.User.FullName,
                Email = student.User.Email!,
                Phone = student.User.PhoneNumber,
                RegistrationNumber = student.RegistrationNumber,
                Department = student.Department,
                Semester = student.Semester,
                RouteId = student.RouteId
            }).SingleOrDefaultAsync();
    }

    public async Task<IReadOnlyList<string>> UpdateAsync(StudentInput input)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        var validation = new List<ValidationResult>();
        if (!Validator.TryValidateObject(input, new ValidationContext(input), validation, validateAllProperties: true))
        {
            return validation.Select(result => result.ErrorMessage ?? "Check the student details.").ToArray();
        }

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var student = await db.Students.Include(record => record.User).SingleOrDefaultAsync(record => record.Id == input.Id);
        if (student is null)
        {
            return ["The student record could not be found."];
        }
        if (student.RouteId != input.RouteId &&
            !await db.Routes.AnyAsync(route => route.Id == input.RouteId && route.IsActive))
        {
            return ["Choose an active route before changing the assignment."];
        }

        student.RegistrationNumber = input.RegistrationNumber.Trim().ToUpperInvariant();
        student.Department = input.Department.Trim();
        student.Semester = input.Semester;
        if (student.RouteId != input.RouteId)
        {
            // Keep the stop on the new route: the nearest one to the student's home pin, if they set one.
            student.StopId = await RouteMapService.NearestStopOnRouteAsync(db, input.RouteId, student.HomeLatitude, student.HomeLongitude);
        }

        student.RouteId = input.RouteId;
        student.User.FullName = input.FullName.Trim();
        student.User.PhoneNumber = input.Phone;
        var email = input.Email.Trim();
        var emailChanged = !string.Equals(student.User.Email, email, StringComparison.OrdinalIgnoreCase);
        student.User.Email = email;
        student.User.UserName = email;

        try
        {
            // Identity saves the tracked profile and account in the same database operation.
            var saved = emailChanged ? await users.UpdateSecurityStampAsync(student.User) : await users.UpdateAsync(student.User);
            return saved.Errors.Select(error => error.Description).ToArray();
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return ["That registration number or email is already in use."];
        }
    }

    public async Task<IReadOnlyList<string>> SetActiveAsync(int id, bool active)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var student = await db.Students.Include(record => record.User).Include(record => record.Route)
            .SingleOrDefaultAsync(record => record.Id == id);
        if (student is null)
        {
            return ["The student record could not be found."];
        }
        if (active && !student.Route.IsActive)
        {
            return ["Assign an active route before reactivating this student."];
        }
        if (student.User.IsActive == active)
        {
            return [];
        }

        student.User.IsActive = active;
        var result = await users.UpdateSecurityStampAsync(student.User);
        return result.Errors.Select(error => error.Description).ToArray();
    }

    /// <summary>Deletes a student's account with their boarding-list entries, attendance and signup request.</summary>
    public async Task<IReadOnlyList<string>> DeleteAsync(int id)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var student = await db.Students.Include(record => record.User).SingleOrDefaultAsync(record => record.Id == id);
        if (student is null) return ["The student record could not be found."];

        await db.Attendance.Where(record => record.StudentId == id).ExecuteDeleteAsync();
        await db.TripStudents.Where(entry => entry.StudentId == id).ExecuteDeleteAsync();
        await db.RegistrationRequests.Where(request => request.UserId == student.UserId).ExecuteDeleteAsync();
        var user = student.User;
        db.Students.Remove(student);
        await db.SaveChangesAsync();
        var removed = await users.DeleteAsync(user);
        if (!removed.Succeeded) return removed.Errors.Select(error => error.Description).ToArray();
        await transaction.CommitAsync();
        return [];
    }
}

public sealed record StudentRow(int Id, string RegistrationNumber, string FullName, string Department, int Semester,
    string Route, bool IsActive);
