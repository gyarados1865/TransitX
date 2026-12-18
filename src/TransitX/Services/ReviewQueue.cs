using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;

namespace TransitX.Services;

/// <summary>How many requests wait for the transport office, shown as counts beside the admin menu.</summary>
public sealed class ReviewQueue(IDbContextFactory<ApplicationDbContext> contexts, IOptions<IdentityOptions> options)
{
    /// <summary>The waiting counts for an active administrator, or null for anyone else.</summary>
    public async Task<ReviewCounts?> GetAsync(ClaimsPrincipal principal)
    {
        var claims = options.Value.ClaimsIdentity;
        var userId = principal.FindFirstValue(claims.UserIdClaimType);
        var stamp = principal.FindFirstValue(claims.SecurityStampClaimType);
        if (userId is null || stamp is null || !principal.IsInRole(PortalRoles.Admin)) return null;

        await using var db = await contexts.CreateDbContextAsync();
        var admin = await db.Users.AnyAsync(user => user.Id == userId && user.SecurityStamp == stamp && user.IsActive &&
            db.UserRoles.Any(link => link.UserId == userId && db.Roles.Any(role => role.Id == link.RoleId && role.Name == PortalRoles.Admin)));
        return admin ? await CountAsync(db) : null;
    }

    internal static async Task<ReviewCounts> CountAsync(ApplicationDbContext db) => new(
        await db.RegistrationRequests.CountAsync(request => request.ApprovedAt == null),
        await db.Routes.CountAsync(route => route.Approval == ApprovalStatus.Pending),
        await db.Schedules.CountAsync(schedule => schedule.Approval == ApprovalStatus.Pending),
        await db.Trips.CountAsync(trip => trip.Approval == ApprovalStatus.Pending && trip.Status == TripStatus.Scheduled),
        await db.Drivers.CountAsync(driver => driver.BusId == null && driver.IsActive && driver.User.IsActive));
}

/// <summary>Requests waiting for the office, and approved drivers who are still waiting for a bus because none is free.</summary>
public sealed record ReviewCounts(int Signups, int Routes, int Schedules, int Trips, int DriversWithoutBus = 0)
{
    public int Total => Signups + Routes + Schedules + Trips + DriversWithoutBus;
}
