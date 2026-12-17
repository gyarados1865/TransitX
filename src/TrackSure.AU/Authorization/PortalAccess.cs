using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TrackSure.AU.Data;

namespace TrackSure.AU.Authorization;

public sealed class PortalAccess(
    AuthenticationStateProvider authentication, IDbContextFactory<ApplicationDbContext> contexts,
    IOptions<IdentityOptions> options)
{
    public async Task<string> RequireRoleAsync(string role, CancellationToken cancellationToken = default)
    {
        var principal = (await authentication.GetAuthenticationStateAsync()).User;
        var claims = options.Value.ClaimsIdentity;
        var userId = principal.FindFirstValue(claims.UserIdClaimType);
        var stamp = principal.FindFirstValue(claims.SecurityStampClaimType);
        if (userId is null || stamp is null || !principal.IsInRole(role))
        {
            throw new UnauthorizedAccessException();
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var currentRole = from user in db.Users
                          join assignment in db.UserRoles on user.Id equals assignment.UserId
                          join assignedRole in db.Roles on assignment.RoleId equals assignedRole.Id
                          where user.Id == userId && user.SecurityStamp == stamp && user.IsActive
                             && assignedRole.Name == role
                          select user.Id;
        if (!await currentRole.AnyAsync(cancellationToken))
        {
            throw new UnauthorizedAccessException();
        }

        return userId;
    }
}
