using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;
using Xunit;

namespace TransitX.Tests;

/// <summary>An HTTP client signed in as a temporary administrator, removed again on disposal.</summary>
internal sealed class SignedInAdmin : IAsyncDisposable
{
    private readonly AsyncServiceScope scope;
    private readonly ApplicationUser user;

    private SignedInAdmin(AsyncServiceScope scope, ApplicationUser user, HttpClient client)
    {
        this.scope = scope;
        this.user = user;
        Client = client;
    }

    public HttpClient Client { get; }
    public string UserId => user.Id;

    public static async Task<SignedInAdmin> CreateAsync(WebApplicationFactory<Program> application)
    {
        var scope = application.Services.CreateAsyncScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        if (!await roles.RoleExistsAsync(PortalRoles.Admin)) Assert.True((await roles.CreateAsync(new IdentityRole(PortalRoles.Admin))).Succeeded);
        var email = $"portal-admin-{Guid.NewGuid():N}@example.test";
        var password = $"Test!{Guid.NewGuid():N}9a";
        var user = new ApplicationUser { FullName = "Portal Test Admin", Email = email, UserName = email };
        Assert.True((await users.CreateAsync(user, password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, PortalRoles.Admin)).Succeeded);

        var client = application.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var form = await client.GetStringAsync("/login/admin");
        using var login = await client.PostAsync("/login/admin", new FormUrlEncodedContent(
        [
            new("__RequestVerificationToken", HiddenInput(form, "__RequestVerificationToken")),
            new("_handler", HiddenInput(form, "_handler")),
            new("Input.Email", email),
            new("Input.Password", password)
        ]));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        return new SignedInAdmin(scope, user, client);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.True((await users.DeleteAsync(user)).Succeeded);
        await scope.DisposeAsync();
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

[Collection("Portal workflow tests")]
public sealed class AdminPortalTests(WebApplicationFactory<Program> application) : IClassFixture<WebApplicationFactory<Program>>
{
    [DatabaseFact]
    public async Task TheOfficePlansRoutesFromTheRoutesPage()
    {
        await using var admin = await SignedInAdmin.CreateAsync(application);
        await using var scope = application.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var token = Guid.NewGuid().ToString("N");
        var route = new TransportRoute
        {
            RouteName = $"Waiting route {token}", StartPoint = "Bahria Town", EndPoint = "Air University",
            Approval = ApprovalStatus.Pending, IsActive = false, SubmittedAt = DateTimeOffset.UtcNow
        };
        db.Routes.Add(route);
        await db.SaveChangesAsync();
        try
        {
            var page = await admin.Client.GetStringAsync("/admin/routes");
            Assert.Contains("All routes", page);
            Assert.Contains("New route", page);
            Assert.Contains(route.RouteName, page);
            Assert.Contains("Waiting for approval", page);
            Assert.Contains(">Plan stops</button>", page);
            Assert.Contains(">Put in service</button>", page);

            // A link with the route opens its editor, with the place search and the route's details.
            db.RouteStops.Add(new RouteStop { RouteId = route.Id, StopName = $"Editor stop {token}", StopOrder = 1, Latitude = 33.69, Longitude = 73.02 });
            await db.SaveChangesAsync();
            var editor = await admin.Client.GetStringAsync($"/admin/routes?route={route.Id}");
            Assert.Contains("Find a place", editor);
            Assert.Contains("A place, road, area, market or landmark", editor);
            Assert.Contains("Route details and driver", editor);
            Assert.Contains($"Editor stop {token}", editor);
        }
        finally
        {
            await db.RouteStops.Where(record => record.RouteId == route.Id).ExecuteDeleteAsync();
            await db.Routes.Where(record => record.Id == route.Id).ExecuteDeleteAsync();
        }
    }

    [DatabaseFact]
    public async Task TheOfficeReviewsSchedulesAndTripsWithoutCreatingThem()
    {
        await using var admin = await SignedInAdmin.CreateAsync(application);
        await using var scope = application.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var token = Guid.NewGuid().ToString("N");
        var route = new TransportRoute { RouteName = $"Schedule review route {token}", StartPoint = "Bahria Town", EndPoint = "Air University" };
        db.Routes.Add(route);
        await db.SaveChangesAsync();
        db.Schedules.Add(new Schedule
        {
            RouteId = route.Id, DepartureTime = new(7, 10), ExpectedArrivalTime = new(7, 55), OperatingDays = OperatingDays.Monday,
            IsActive = false, Approval = ApprovalStatus.Pending, SubmittedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        try
        {
            var schedules = await admin.Client.GetStringAsync("/admin/schedules");
            Assert.Contains("Schedule requests", schedules);
            Assert.Contains(route.RouteName, schedules);
            Assert.Contains("Waiting for approval", schedules);
            Assert.Contains(">Approve</button>", schedules);
            Assert.DoesNotContain("Add schedule", schedules);
            Assert.DoesNotContain("Save schedule", schedules);
            Assert.Matches("data-review-count=\"schedules\"[^>]*>[1-9]", schedules);

            using var summary = System.Text.Json.JsonDocument.Parse(await admin.Client.GetStringAsync("/account/notifications/summary"));
            Assert.True(summary.RootElement.GetProperty("reviews").GetProperty("schedules").GetInt32() >= 1);
            var dashboard = await admin.Client.GetStringAsync("/admin");
            Assert.Contains("Waiting for review", dashboard);

            var drivers = await admin.Client.GetStringAsync("/admin/drivers");
            Assert.Contains("<th scope=\"col\">Bus</th>", drivers);
            Assert.DoesNotContain("Assigned route", drivers);
            var buses = await admin.Client.GetStringAsync("/admin/buses");
            Assert.Contains("<th scope=\"col\">Driver</th>", buses);
            Assert.DoesNotContain(">Delete<", buses);

            var trips = await admin.Client.GetStringAsync("/admin/trips");
            Assert.Contains("Trip requests and history", trips);
            Assert.DoesNotContain("Create trip", trips);
            Assert.DoesNotContain("Save trip", trips);
        }
        finally
        {
            await db.Schedules.Where(record => record.RouteId == route.Id).ExecuteDeleteAsync();
            await db.Routes.Where(record => record.Id == route.Id).ExecuteDeleteAsync();
        }
    }

    [DatabaseFact]
    public async Task EveryAdminPageLoadsWithoutErrors()
    {
        await using var admin = await SignedInAdmin.CreateAsync(application);
        foreach (var path in new[]
        {
            "/admin", "/admin/registrations", "/admin/students", "/admin/drivers", "/admin/buses", "/admin/routes",
            "/admin/schedules", "/admin/trips", "/admin/attendance", "/admin/announcements"
        })
        {
            using var response = await admin.Client.GetAsync(path);
            Assert.True(response.StatusCode == System.Net.HttpStatusCode.OK, $"{path} returned {response.StatusCode}.");
            var page = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("could not be completed", page);
            Assert.DoesNotContain("no longer has access", page);
            Assert.DoesNotContain("could not load", page);
        }
    }
}
