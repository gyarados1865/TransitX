using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;
using TransitX.Services;
using TransitX.ViewModels;
using Xunit;

namespace TransitX.Tests;

[Collection("Portal workflow tests")]
public sealed class AuthenticationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> application;

    public AuthenticationTests(WebApplicationFactory<Program> application)
    {
        this.application = application;
    }

    [Theory]
    [InlineData("/admin")]
    [InlineData("/admin/registrations")]
    [InlineData("/admin/students")]
    [InlineData("/admin/drivers")]
    [InlineData("/admin/buses")]
    [InlineData("/admin/routes")]
    [InlineData("/admin/schedules")]
    [InlineData("/admin/trips")]
    [InlineData("/driver/trips")]
    [InlineData("/admin/attendance")]
    [InlineData("/admin/trips/1/attendance")]
    [InlineData("/driver/trips/1/attendance")]
    [InlineData("/student/attendance")]
    [InlineData("/driver")]
    [InlineData("/driver/route")]
    [InlineData("/driver/riders")]
    [InlineData("/student")]
    [InlineData("/student/route")]
    [InlineData("/student/trips")]
    public async Task AnonymousVisitorsAreChallenged(string path)
    {
        using var client = CreateClient();
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/login?", response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task HealthCheckAnswersWithoutSigningIn()
    {
        using var client = CreateClient();
        using var response = await client.GetAsync("/healthz");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("ok", await response.Content.ReadAsStringAsync());
    }

    [DatabaseFact]
    public async Task SignInKeysAreStoredInTheDatabaseForAnyServer()
    {
        // As in the container: rendering a form issues an antiforgery token, which needs a key.
        await using var host = application.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?> { ["DataProtection:KeyStore"] = "Database" })));
        using var client = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Contains("__RequestVerificationToken", await client.GetStringAsync("/login/student"));
        var repository = host.Services.GetRequiredService<IOptions<Microsoft.AspNetCore.DataProtection.KeyManagement.KeyManagementOptions>>().Value.XmlRepository;
        Assert.IsType<Microsoft.AspNetCore.DataProtection.EntityFrameworkCore.EntityFrameworkCoreXmlRepository<ApplicationDbContext>>(repository);
        await using var scope = application.Services.CreateAsyncScope();
        var keys = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().DataProtectionKeys.AsNoTracking()
            .Select(key => key.Xml).ToListAsync();
        Assert.NotEmpty(keys);
        // A key encrypted with Windows DPAPI could not be read by a Linux host such as Render.
        Assert.All(keys, xml => Assert.DoesNotContain("Dpapi", xml ?? "", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task SignInShowsARecoverableMessageWhenTheDatabaseIsUnavailable()
    {
        await using var host = application.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:TransitX"] = "" })));
        using var client = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var attemptedPassword = $"Test!{Guid.NewGuid():N}9a";
        using var response = await PostLoginAsync(client, "unavailable@example.test", attemptedPassword);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Sign-in is temporarily unavailable", html);
        Assert.DoesNotContain(attemptedPassword, html);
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

            using var wrongPortal = await PostLoginAsync(client, email, password, "/login/driver");
            Assert.Equal(HttpStatusCode.OK, wrongPortal.StatusCode);
            Assert.Contains("Sign-in failed", await wrongPortal.Content.ReadAsStringAsync());
            using var challengeAfterWrongPortal = await client.GetAsync("/student");
            Assert.Equal(HttpStatusCode.Redirect, challengeAfterWrongPortal.StatusCode);

            using var login = await PostLoginAsync(client, email, password, "/login/student");
            Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
            Assert.Equal("/student", new Uri(client.BaseAddress!, login.Headers.Location!).AbsolutePath);

            using var admin = await client.GetAsync("/admin/registrations");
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
            Assert.Contains("Pending applications", await client.GetStringAsync("/admin/registrations"));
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

    [DatabaseFact]
    public async Task AdministratorCanFilterEditAndDeactivateStudent()
    {
        await using var scope = application.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var signIn = services.GetRequiredService<SignInManager<ApplicationUser>>();
        var roles = services.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in new[] { PortalRoles.Admin, PortalRoles.Student })
        {
            if (!await roles.RoleExistsAsync(role))
            {
                Assert.True((await roles.CreateAsync(new IdentityRole(role))).Succeeded);
            }
        }

        var fixture = Guid.NewGuid().ToString("N");
        var adminEmail = $"student-admin-{fixture}@example.test";
        var studentEmail = $"student-test-{fixture}@example.test";
        var password = $"Test!{Guid.NewGuid():N}9a";
        var admin = new ApplicationUser { UserName = adminEmail, Email = adminEmail, FullName = "Student test administrator" };
        var firstRoute = new TransportRoute { RouteName = $"First route {fixture}", StartPoint = "Campus", EndPoint = "Station" };
        var secondRoute = new TransportRoute { RouteName = $"Second route {fixture}", StartPoint = "Campus", EndPoint = "Library" };
        db.Routes.AddRange(firstRoute, secondRoute);
        await db.SaveChangesAsync();
        Assert.True((await users.CreateAsync(admin, password)).Succeeded);

        try
        {
            Assert.True((await users.AddToRoleAsync(admin, PortalRoles.Admin)).Succeeded);
            var state = new TestAuthenticationState { User = await signIn.CreateUserPrincipalAsync(admin) };
            var contexts = services.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
            var scopes = services.GetRequiredService<IServiceScopeFactory>();
            var access = new PortalAccess(state, contexts, services.GetRequiredService<IOptions<IdentityOptions>>());
            var provisioning = new AccountProvisioning(access, scopes);
            var management = new StudentManagement(access, contexts, scopes);

            var input = new AccountInput
            {
                Role = PortalRoles.Student,
                FullName = "Temporary student",
                Email = studentEmail,
                Password = password,
                RegistrationNumber = TestData.Registration(fixture),
                Phone = "03001234567",
                Department = "Computer Science",
                Semester = 4,
                RouteId = firstRoute.Id
            };
            Assert.Empty(await provisioning.CreateAsync(input));
            input.Email = $"duplicate-student-{fixture}@example.test";
            Assert.NotEmpty(await provisioning.CreateAsync(input));
            Assert.Null(await users.FindByEmailAsync(input.Email));

            var page = await management.ListAsync(fixture, "computer", firstRoute.Id, 1);
            var student = Assert.Single(page.Items);
            Assert.Empty((await management.ListAsync(fixture, "computer", secondRoute.Id, 1)).Items);
            var editor = await management.FindAsync(student.Id);
            Assert.NotNull(editor);
            editor.Email = "invalid email";
            Assert.NotEmpty(await management.UpdateAsync(editor));
            editor.Email = studentEmail;
            editor.Phone = " ";
            editor.RouteId = secondRoute.Id;
            editor.Semester = 5;
            Assert.Empty(await management.UpdateAsync(editor));
            Assert.Null((await management.FindAsync(student.Id))?.Phone);
            Assert.Equal(5, Assert.Single((await management.ListAsync(fixture, null, secondRoute.Id, 1)).Items).Semester);

            Assert.Empty(await management.SetActiveAsync(student.Id, false));
            Assert.False(Assert.Single((await management.ListAsync(fixture, null, 0, 1)).Items).IsActive);
            Assert.Empty(await management.SetActiveAsync(student.Id, true));
            Assert.True(Assert.Single((await management.ListAsync(fixture, null, 0, 1)).Items).IsActive);

            using var client = CreateClient();
            using var login = await PostLoginAsync(client, adminEmail, password);
            Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
            var directory = await client.GetStringAsync("/admin/students");
            Assert.Contains("Student directory", directory);
            Assert.Contains("Temporary student", directory);

            state.User = new ClaimsPrincipal(new ClaimsIdentity());
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => management.FindAsync(student.Id));
        }
        finally
        {
            var student = await users.FindByEmailAsync(studentEmail);
            if (student is not null)
            {
                await db.Students.Where(record => record.UserId == student.Id).ExecuteDeleteAsync();
                Assert.True((await users.DeleteAsync(student)).Succeeded);
            }
            Assert.True((await users.DeleteAsync(admin)).Succeeded);
            db.Routes.RemoveRange(firstRoute, secondRoute);
            await db.SaveChangesAsync();
        }
    }

    [Theory]
    [InlineData("student", "Student")]
    [InlineData("driver", "Driver")]
    [InlineData("admin", "Administrator")]
    public async Task EachPortalHasADiscoverableSignIn(string slug, string name)
    {
        using var client = CreateClient();
        var path = $"/login/{slug}";
        Assert.Contains($"href=\"{path}\"", await client.GetStringAsync("/"));
        var signIn = await client.GetStringAsync(path);
        Assert.Contains($"{name} sign-in", signIn);
        Assert.Contains("href=\"/account-access\"", signIn);
        Assert.NotEmpty(HiddenInput(signIn, "__RequestVerificationToken"));
    }

    [Theory]
    [InlineData("student", "Student registration number", "Driver license number")]
    [InlineData("driver", "Driver license number", "Student registration number")]
    public async Task SignupFormsExposeOnlyTheMatchingProfileFields(string portal, string expected, string other)
    {
        using var client = CreateClient();
        Assert.Contains($"href=\"/signup/{portal}\"", await client.GetStringAsync($"/login/{portal}"));
        var form = await client.GetStringAsync($"/signup/{portal}");
        Assert.Contains(expected, form);
        Assert.DoesNotContain(other, form);
        Assert.Contains("Confirm password", form);
        Assert.NotEmpty(HiddenInput(form, "__RequestVerificationToken"));
        // Only students pin a home on the signup map.
        Assert.Equal(portal == "student", form.Contains("name=\"Input.HomeLatitude\""));
        Assert.Equal(portal == "student", form.Contains("data-home-picker"));
        using var adminSignup = await client.GetAsync("/signup/admin");
        Assert.Equal(HttpStatusCode.Redirect, adminSignup.StatusCode);
        Assert.EndsWith("/#portals", adminSignup.Headers.Location?.OriginalString);
    }

    [Theory]
    [InlineData("/signup")]
    [InlineData("/admin/accounts")]
    public async Task RemovedPagesAreNotServed(string path)
    {
        using var client = CreateClient();
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task PublicPagesLinkEachDestinationOnce()
    {
        using var client = CreateClient();
        var home = await client.GetStringAsync("/");
        Assert.Single(Regex.Matches(home, "href=\"/account-access\""));
        Assert.DoesNotContain("href=\"/signup\"", home);
        var studentSignIn = await client.GetStringAsync("/login/student");
        Assert.Single(Regex.Matches(studentSignIn, "href=\"/account-access\""));
        Assert.Single(Regex.Matches(studentSignIn, "href=\"/signup/student\""));
        Assert.DoesNotContain("href=\"/signup/", await client.GetStringAsync("/login/admin"));
    }

    [DatabaseFact]
    public async Task PublicSignupsWaitForApprovalAndCreateTheCorrectProfiles()
    {
        await using var admin = await AdminTestSession.CreateAsync(application.Services);
        var db = admin.Database;
        var campus = application.Services.GetRequiredService<IOptions<CampusOptions>>();
        var service = new RegistrationService(admin.Access, admin.Scopes, campus);
        var tag = Guid.NewGuid().ToString("N");
        var registration = TestData.Registration(tag);
        // A home a little way from campus, with the test route's only stop on the same spot so it is the nearest stop.
        var home = (Latitude: Math.Round(campus.Value.Latitude + 0.0123457, 6), Longitude: Math.Round(campus.Value.Longitude + 0.0098765, 6));
        var studentEmail = $"signup-student-{tag}@example.test";
        var driverEmail = $"signup-driver-{tag}@example.test";
        var password = $"Test!{Guid.NewGuid():N}9a";
        var route = new TransportRoute { RouteName = $"Signup route {tag}", StartPoint = "Campus", EndPoint = "Station" };
        route.Stops.Add(new RouteStop { StopName = $"Signup stop {tag}", StopOrder = 1, Latitude = home.Latitude, Longitude = home.Longitude });
        // The bus starts out of service, so the driver approved below finds no free bus at first.
        var bus = new Bus { RegistrationNumber = $"S-{tag}", Model = "Signup test bus", Capacity = 30, Status = BusStatus.Maintenance };
        db.AddRange(route, bus);
        await db.SaveChangesAsync();
        using var studentClient = CreateClient();
        using var driverClient = CreateClient();

        try
        {
            // Students must pin a home within the service area.
            using var homeless = await PostSignupAsync(studentClient, "student", studentEmail, password, registration, null);
            Assert.Equal(HttpStatusCode.OK, homeless.StatusCode);
            Assert.Contains("Pin your home on the map", await homeless.Content.ReadAsStringAsync());
            using var faraway = await PostSignupAsync(studentClient, "student", studentEmail, password, registration, (24.86, 67.01));
            Assert.Contains("Choose a point within", await faraway.Content.ReadAsStringAsync());
            Assert.False(await db.Users.AnyAsync(user => user.Email == studentEmail));

            using var studentSignup = await PostSignupAsync(studentClient, "student", studentEmail, password, registration, home);
            Assert.Equal(HttpStatusCode.Redirect, studentSignup.StatusCode);
            Assert.EndsWith("/signup/student/submitted", studentSignup.Headers.Location!.OriginalString);
            using var repeated = await PostSignupAsync(studentClient, "student", studentEmail, password + "!", registration, home);
            Assert.Equal(studentSignup.Headers.Location, repeated.Headers.Location);

            var studentRequest = await FindRequestAsync(studentEmail);
            Assert.Equal(PortalRoles.Student, studentRequest.Role);
            Assert.False(studentRequest.User.IsActive);
            Assert.NotEmpty(studentRequest.User.PasswordHash!);
            Assert.NotEqual(password, studentRequest.User.PasswordHash);
            Assert.False(await db.UserRoles.AnyAsync(assignment => assignment.UserId == studentRequest.UserId));
            Assert.False(await db.Students.AnyAsync(student => student.UserId == studentRequest.UserId));

            using var pendingLogin = await PostLoginAsync(studentClient, studentEmail, password, "/login/student");
            Assert.Equal(HttpStatusCode.OK, pendingLogin.StatusCode);
            Assert.Contains("Sign-in failed", await pendingLogin.Content.ReadAsStringAsync());
            Assert.Equal((home.Latitude, home.Longitude), (studentRequest.HomeLatitude, studentRequest.HomeLongitude));
            Assert.True(Assert.Single((await service.ListPendingAsync(1)).Items, row => row.Id == studentRequest.Id).HasHome);
            var preview = await service.PreviewStopAsync(studentRequest.Id);
            Assert.NotNull(preview);
            Assert.Equal((route.Id, $"Signup stop {tag}"), (preview.RouteId, preview.Stop));
            Assert.True(preview.Meters < 1);

            // Approval puts the student on the nearest stop's route, whatever route the office passes.
            var approvals = await Task.WhenAll(service.ApproveAsync(studentRequest.Id), service.ApproveAsync(studentRequest.Id, 1));
            Assert.Single(approvals, result => result.Errors.Count == 0 && result.Warning is null);
            Assert.Single(approvals, result => result.Errors.Count > 0);
            var reviewed = await FindRequestAsync(studentEmail);
            Assert.NotNull(reviewed.ApprovedAt);
            Assert.NotNull(reviewed.ApprovedByUserId);
            Assert.True(reviewed.User.IsActive);
            var profile = await db.Students.AsNoTracking().SingleAsync(student => student.UserId == reviewed.UserId);
            Assert.Equal((route.Id, preview.StopId, home.Latitude, home.Longitude),
                (profile.RouteId, profile.StopId!.Value, profile.HomeLatitude!.Value, profile.HomeLongitude!.Value));
            Assert.Contains($"Signup stop {tag}", await db.Notifications.Where(notice => notice.UserId == reviewed.UserId &&
                notice.Title == "Welcome to TransitX").Select(notice => notice.Body).SingleAsync());
            Assert.DoesNotContain((await service.ListPendingAsync(1)).Items, row => row.Id == studentRequest.Id);

            using var approvedLogin = await PostLoginAsync(studentClient, studentEmail, password, "/login/student");
            Assert.Equal(HttpStatusCode.Redirect, approvedLogin.StatusCode);
            Assert.EndsWith("/student", approvedLogin.Headers.Location!.OriginalString);
            var studentAccess = await admin.AccessForAsync(reviewed.User);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new RegistrationService(studentAccess, admin.Scopes, campus).ListPendingAsync(1));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new RegistrationService(studentAccess, admin.Scopes, campus).PreviewStopAsync(studentRequest.Id));
            using var deniedQueue = await studentClient.GetAsync("/admin/registrations");
            Assert.Contains("/access-denied?", deniedQueue.Headers.Location?.OriginalString);

            using var driverSignup = await PostSignupAsync(driverClient, "driver", driverEmail, password, tag, null);
            Assert.Equal(HttpStatusCode.Redirect, driverSignup.StatusCode);
            var driverRequest = await FindRequestAsync(driverEmail);
            Assert.Equal(PortalRoles.Driver, driverRequest.Role);
            Assert.False(driverRequest.User.IsActive);
            Assert.Empty(await service.DeclineAsync(driverRequest.Id));
            Assert.False(await db.Users.AnyAsync(user => user.Email == driverEmail));

            using var resubmitted = await PostSignupAsync(driverClient, "driver", driverEmail, password, tag, null);
            Assert.Equal(HttpStatusCode.Redirect, resubmitted.StatusCode);
            driverRequest = await FindRequestAsync(driverEmail);
            // With no bus free, approval works but warns the office, on the page and in every administrator's notifications.
            var driverApproval = await service.ApproveAsync(driverRequest.Id, 0);
            Assert.Empty(driverApproval.Errors);
            Assert.Contains("No bus is free", driverApproval.Warning);
            Assert.True(await db.Drivers.AnyAsync(driver => driver.UserId == driverRequest.UserId && driver.BusId == null));
            Assert.True(await db.Notifications.AnyAsync(notice => notice.UserId == admin.UserId && notice.Title == "No bus for a driver" &&
                notice.Body.Contains(tag)));
            await using (var scope = application.Services.CreateAsyncScope())
            {
                var counts = await scope.ServiceProvider.GetRequiredService<ReviewQueue>().GetAsync(admin.Principal);
                Assert.True(counts!.DriversWithoutBus >= 1);
            }

            // Returning the bus to service gives it to the waiting driver automatically, and tells them which one it is.
            var buses = new BusManagement(admin.Access, admin.Contexts);
            var busInput = await buses.FindAsync(bus.Id);
            busInput!.Status = BusStatus.Active;
            Assert.Empty(await buses.SaveAsync(busInput));
            Assert.True(await db.Drivers.AnyAsync(driver => driver.UserId == driverRequest.UserId && driver.BusId == bus.Id));
            Assert.Contains(bus.RegistrationNumber.ToUpperInvariant(), await db.Notifications.Where(notice => notice.UserId == driverRequest.UserId &&
                notice.Title == "Bus assigned").Select(notice => notice.Body).SingleAsync(), StringComparison.OrdinalIgnoreCase);
            using var driverLogin = await PostLoginAsync(driverClient, driverEmail, password, "/login/driver");
            Assert.Equal(HttpStatusCode.Redirect, driverLogin.StatusCode);
            Assert.EndsWith("/driver", driverLogin.Headers.Location!.OriginalString);
        }
        finally
        {
            var ids = await db.Users.Where(user => user.Email == studentEmail || user.Email == driverEmail)
                .Select(user => user.Id).ToListAsync();
            await db.RegistrationRequests.Where(row => ids.Contains(row.UserId)).ExecuteDeleteAsync();
            await db.Students.Where(row => ids.Contains(row.UserId)).ExecuteDeleteAsync();
            await db.Drivers.Where(row => ids.Contains(row.UserId)).ExecuteDeleteAsync();
            await db.Users.Where(row => ids.Contains(row.Id)).ExecuteDeleteAsync();
            // Signups and the missing bus also notified every administrator; remove those notices too.
            await db.Notifications.Where(notice => notice.Body.Contains(tag)).ExecuteDeleteAsync();
            await db.RouteStops.Where(row => row.RouteId == route.Id).ExecuteDeleteAsync();
            await db.Routes.Where(row => row.Id == route.Id).ExecuteDeleteAsync();
            await db.Buses.Where(row => row.Id == bus.Id).ExecuteDeleteAsync();
        }

        Task<RegistrationRequest> FindRequestAsync(string email) => db.RegistrationRequests.AsNoTracking()
            .Include(row => row.User).SingleAsync(row => row.User.Email == email);
    }

    private static async Task<HttpResponseMessage> PostSignupAsync(HttpClient client, string role, string email, string password, string identifier,
        (double Latitude, double Longitude)? home)
    {
        var path = $"/signup/{role}";
        var form = await client.GetStringAsync(path);
        return await client.PostAsync(path, new FormUrlEncodedContent(
        [
            new("Input.HomeLatitude", home?.Latitude.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? ""),
            new("Input.HomeLongitude", home?.Longitude.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? ""),
            new("__RequestVerificationToken", HiddenInput(form, "__RequestVerificationToken")),
            new("_handler", HiddenInput(form, "_handler")),
            new("Input.FullName", "Test Applicant"),
            new("Input.Email", email),
            new("Input.Password", password),
            new("Input.ConfirmPassword", password),
            new("Input.RegistrationNumber", role == "student" ? identifier : ""),
            new("Input.Semester", "3"),
            new("Input.Department", "Computing"),
            new("Input.LicenseNumber", identifier)
        ]));
    }

    private HttpClient CreateClient() => application.CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false
    });

    private static async Task<HttpResponseMessage> PostLoginAsync(HttpClient client, string email, string password, string path = "/login")
    {
        var form = await client.GetStringAsync(path);
        return await client.PostAsync(path, new FormUrlEncodedContent(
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
