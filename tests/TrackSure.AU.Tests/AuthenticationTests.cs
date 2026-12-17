using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TrackSure.AU.Authorization;
using TrackSure.AU.Data;
using TrackSure.AU.Models;
using TrackSure.AU.Services;
using TrackSure.AU.ViewModels;
using Xunit;

namespace TrackSure.AU.Tests;

public sealed class AuthenticationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> application;

    public AuthenticationTests(WebApplicationFactory<Program> application)
    {
        this.application = application;
    }

    [Theory]
    [InlineData("/admin")]
    [InlineData("/admin/accounts")]
    [InlineData("/driver")]
    [InlineData("/student")]
    public async Task AnonymousVisitorsAreChallenged(string path)
    {
        using var client = CreateClient();
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/login?", response.Headers.Location?.ToString());
    }

    [DatabaseFact]
    public async Task StudentSignInRespectsRoleAndLogoutRequiresAntiforgery()
    {
        using var client = CreateClient();
        await using var scope = application.Services.CreateAsyncScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        if (!await roles.RoleExistsAsync(PortalRoles.Student))
        {
            Assert.True((await roles.CreateAsync(new IdentityRole(PortalRoles.Student))).Succeeded);
        }

        var email = $"auth-test-{Guid.NewGuid():N}@example.test";
        var password = $"Test!{Guid.NewGuid():N}9a";
        var user = new ApplicationUser { FullName = "Authentication test user", Email = email, UserName = email };
        Assert.True((await users.CreateAsync(user, password)).Succeeded);

        try
        {
            Assert.True((await users.AddToRoleAsync(user, PortalRoles.Student)).Succeeded);

            using var wrongPassword = await PostLoginAsync(client, email, password + "!");
            Assert.Equal(HttpStatusCode.OK, wrongPassword.StatusCode);
            Assert.Contains("Sign-in failed", await wrongPassword.Content.ReadAsStringAsync());

            using var login = await PostLoginAsync(client, email, password);
            Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
            Assert.Equal("/dashboard", new Uri(client.BaseAddress!, login.Headers.Location!).AbsolutePath);

            using var admin = await client.GetAsync("/admin/accounts");
            Assert.Equal(HttpStatusCode.Redirect, admin.StatusCode);
            Assert.Contains("/access-denied?", admin.Headers.Location?.ToString());

            using var student = await client.GetAsync("/student");
            Assert.Equal(HttpStatusCode.OK, student.StatusCode);
            var token = HiddenInput(await student.Content.ReadAsStringAsync(), "__RequestVerificationToken");
            using var missingToken = await client.PostAsync("/logout", new FormUrlEncodedContent([]));
            Assert.Equal(HttpStatusCode.BadRequest, missingToken.StatusCode);

            using var logout = await client.PostAsync("/logout", new FormUrlEncodedContent(
                [new("__RequestVerificationToken", token)]));
            Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);

            using var challenge = await client.GetAsync("/student");
            Assert.Equal(HttpStatusCode.Redirect, challenge.StatusCode);
            Assert.Contains("/login?", challenge.Headers.Location?.ToString());

            await db.Entry(user).ReloadAsync();
            user.IsActive = false;
            Assert.True((await users.UpdateAsync(user)).Succeeded);
            using var inactive = await PostLoginAsync(client, email, password);
            Assert.Equal(HttpStatusCode.OK, inactive.StatusCode);
            Assert.Contains("Sign-in failed", await inactive.Content.ReadAsStringAsync());
        }
        finally
        {
            await db.Entry(user).ReloadAsync();
            Assert.True((await users.DeleteAsync(user)).Succeeded);
        }
    }

    [DatabaseFact]
    public async Task OnlyAnAdministratorCanProvisionADriverProfile()
    {
        await using var scope = application.Services.CreateAsyncScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var state = new TestAuthenticationState();
        var access = new PortalAccess(state, scope.ServiceProvider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>(),
            scope.ServiceProvider.GetRequiredService<IOptions<IdentityOptions>>());
        var provisioning = new AccountProvisioning(access, scope.ServiceProvider.GetRequiredService<IServiceScopeFactory>());
        foreach (var name in new[] { PortalRoles.Admin, PortalRoles.Driver })
        {
            if (!await roles.RoleExistsAsync(name))
            {
                Assert.True((await roles.CreateAsync(new IdentityRole(name))).Succeeded);
            }
        }

        var adminEmail = $"admin-test-{Guid.NewGuid():N}@example.test";
        var adminPassword = $"Test!{Guid.NewGuid():N}9a";
        var admin = new ApplicationUser { UserName = adminEmail, Email = adminEmail, FullName = "Temporary test administrator" };
        Assert.True((await users.CreateAsync(admin, adminPassword)).Succeeded);
        var driverEmail = $"driver-test-{Guid.NewGuid():N}@example.test";
        var input = new AccountInput
        {
            Role = PortalRoles.Driver,
            FullName = "Temporary test driver",
            Email = driverEmail,
            Password = $"Test!{Guid.NewGuid():N}9a",
            LicenseNumber = Guid.NewGuid().ToString("N")
        };

        try
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => provisioning.CreateAsync(input));
            Assert.True((await users.AddToRoleAsync(admin, PortalRoles.Admin)).Succeeded);
            var signIn = scope.ServiceProvider.GetRequiredService<SignInManager<ApplicationUser>>();
            state.User = await signIn.CreateUserPrincipalAsync(admin);
            var dashboard = new AdminDashboardService(access,
                scope.ServiceProvider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>());
            var before = await dashboard.GetAsync();
            Assert.Empty(await provisioning.CreateAsync(input));
            Assert.NotEmpty(await provisioning.CreateAsync(input));
            Assert.Equal(before.Drivers + 1, (await dashboard.GetAsync()).Drivers);

            using var client = CreateClient();
            using var login = await PostLoginAsync(client, adminEmail, adminPassword);
            Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
            var overview = await client.GetStringAsync("/admin");
            Assert.Contains("Recent trips", overview);
            Assert.Contains("Recent attendance", overview);
            Assert.Contains("lib/bootstrap/bootstrap.min", overview);

            var driver = await users.FindByEmailAsync(driverEmail);
            Assert.NotNull(driver);
            Assert.True(await users.IsInRoleAsync(driver, PortalRoles.Driver));
            Assert.True(await db.Drivers.AnyAsync(profile => profile.UserId == driver.Id));
            state.User = await signIn.CreateUserPrincipalAsync(driver);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => provisioning.CreateAsync(input));
        }
        finally
        {
            var driver = await users.FindByEmailAsync(driverEmail);
            if (driver is not null)
            {
                await db.Drivers.Where(profile => profile.UserId == driver.Id).ExecuteDeleteAsync();
                Assert.True((await users.DeleteAsync(driver)).Succeeded);
            }
            Assert.True((await users.DeleteAsync(admin)).Succeeded);
        }
    }

    private sealed class TestAuthenticationState : AuthenticationStateProvider
    {
        public ClaimsPrincipal User { get; set; } = new(new ClaimsIdentity());

        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(User));
    }

    private HttpClient CreateClient() => application.CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false
    });

    private static async Task<HttpResponseMessage> PostLoginAsync(HttpClient client, string email, string password)
    {
        var form = await client.GetStringAsync("/login");
        return await client.PostAsync("/login", new FormUrlEncodedContent(
        [
            new("__RequestVerificationToken", HiddenInput(form, "__RequestVerificationToken")),
            new("_handler", HiddenInput(form, "_handler")),
            new("Input.Email", email),
            new("Input.Password", password)
        ]));
    }

    private static string HiddenInput(string html, string name)
    {
        var input = Regex.Match(html, $"""<input\b[^>]*\bname="{Regex.Escape(name)}"[^>]*>""");
        Assert.True(input.Success, $"The form field {name} was missing.");
        var value = Regex.Match(input.Value, @"\bvalue=""([^""]*)""");
        Assert.True(value.Success, $"The form field {name} had no value.");
        return WebUtility.HtmlDecode(value.Groups[1].Value);
    }
}
