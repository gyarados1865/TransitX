using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;
using Xunit;

namespace TransitX.Tests;

internal sealed class AdminTestSession : IAsyncDisposable
{
    private readonly AsyncServiceScope scope;
    private readonly ApplicationUser administrator;

    private AdminTestSession(AsyncServiceScope scope, ApplicationUser administrator, ClaimsPrincipal principal)
    {
        this.scope = scope;
        this.administrator = administrator;
        Database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Contexts = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
        Scopes = scope.ServiceProvider.GetRequiredService<IServiceScopeFactory>();
        var options = scope.ServiceProvider.GetRequiredService<IOptions<IdentityOptions>>();
        Access = new PortalAccess(new FixedAuthenticationState(principal), Contexts, options);
        Principal = principal;
    }

    public ApplicationDbContext Database { get; }
    public string UserId => administrator.Id;
    public UserManager<ApplicationUser> Users { get; }
    public IDbContextFactory<ApplicationDbContext> Contexts { get; }
    public IServiceScopeFactory Scopes { get; }
    public PortalAccess Access { get; }

    /// <summary>The temporary administrator as a signed-in request would carry them.</summary>
    public ClaimsPrincipal Principal { get; }

    public Task<ClaimsPrincipal> PrincipalForAsync(ApplicationUser user) =>
        scope.ServiceProvider.GetRequiredService<SignInManager<ApplicationUser>>().CreateUserPrincipalAsync(user);

    public async Task<PortalAccess> AccessForAsync(ApplicationUser user)
    {
        var signIn = scope.ServiceProvider.GetRequiredService<SignInManager<ApplicationUser>>();
        var principal = await signIn.CreateUserPrincipalAsync(user);
        var options = scope.ServiceProvider.GetRequiredService<IOptions<IdentityOptions>>();
        return new PortalAccess(new FixedAuthenticationState(principal), Contexts, options);
    }

    public static async Task<AdminTestSession> CreateAsync(IServiceProvider services)
    {
        var scope = services.CreateAsyncScope();
        try
        {
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(467121861743658967)");
            foreach (var role in new[] { PortalRoles.Admin, PortalRoles.Driver, PortalRoles.Student })
            {
                if (!await roles.RoleExistsAsync(role))
                {
                    Assert.True((await roles.CreateAsync(new IdentityRole(role))).Succeeded);
                }
            }

            var email = $"workflow-test-{Guid.NewGuid():N}@example.test";
            var admin = new ApplicationUser { FullName = "Temporary workflow administrator", Email = email, UserName = email };
            Assert.True((await users.CreateAsync(admin, $"Test!{Guid.NewGuid():N}9a")).Succeeded);
            Assert.True((await users.AddToRoleAsync(admin, PortalRoles.Admin)).Succeeded);
            var signIn = scope.ServiceProvider.GetRequiredService<SignInManager<ApplicationUser>>();
            var principal = await signIn.CreateUserPrincipalAsync(admin);
            await transaction.CommitAsync();
            return new AdminTestSession(scope, admin, principal);
        }
        catch
        {
            await scope.DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            var deleted = await Users.DeleteAsync(administrator);
            Assert.True(deleted.Succeeded, string.Join(" ", deleted.Errors.Select(error => $"{error.Code}: {error.Description}")));
        }
        finally
        {
            await scope.DisposeAsync();
        }
    }

    private sealed class FixedAuthenticationState(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(principal));
    }
}
