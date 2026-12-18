using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TransitX.Data;

namespace TransitX.Authorization;

public sealed class PortalAccess(
    AuthenticationStateProvider authentication, IDbContextFactory<ApplicationDbContext> contexts,
    IOptions<IdentityOptions> options)
{
    /// <summary>Confirms the member holds one of the roles and returns their id with the role that matched.</summary>
    public async Task<(string UserId, string Role)> RequireAnyRoleAsync(params string[] roles)
    {
        var principal = (await authentication.GetAuthenticationStateAsync()).User;
        var role = roles.FirstOrDefault(principal.IsInRole) ?? throw new UnauthorizedAccessException();
        return (await RequireRoleAsync(role), role);
    }

    public async Task<string> RequireRoleAsync(string role, CancellationToken cancellationToken = default) =>
        await RequireRoleAsync((await authentication.GetAuthenticationStateAsync()).User, role, cancellationToken);

    /// <summary>
    /// The same check for a request's user, for endpoints outside Blazor where the component authentication state is not set.
    /// </summary>
    public async Task<string> RequireRoleAsync(ClaimsPrincipal principal, string role, CancellationToken cancellationToken = default)
    {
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
