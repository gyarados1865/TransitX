using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TransitX.Authorization;
using TransitX.Models;
using TransitX.Services;
using TransitX.ViewModels;
using Xunit;

namespace TransitX.Tests;

[Collection("Portal workflow tests")]
public sealed class AnnouncementTests(WebApplicationFactory<Program> application) : IClassFixture<WebApplicationFactory<Program>>
{
    [Theory]
    [InlineData("/announcements")]
    [InlineData("/admin/announcements")]
    [InlineData("/admin/attendance/export")]
    [InlineData("/student/attendance/export")]
    public async Task AnonymousVisitorsAreChallenged(string path)
    {
        using var client = application.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/login?", response.Headers.Location?.ToString());
    }

    [Theory]
    [InlineData("Ali Khan", "Ali Khan")]
    [InlineData("Khan, Ali", "\"Khan, Ali\"")]
    [InlineData("He said \"hi\"", "\"He said \"\"hi\"\"\"")]
    [InlineData("two\nlines", "\"two\nlines\"")]
    [InlineData("=HYPERLINK(\"http://x\")", "\"'=HYPERLINK(\"\"http://x\"\")\"")]
    [InlineData("+92 300", "'+92 300")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("-1", "'-1")]
    [InlineData(null, "")]
    public void CsvCellsAreQuotedAndCannotRunFormulas(string? value, string expected) => Assert.Equal(expected, Csv.Cell(value));

    [Fact]
    public void CsvFilesUseOneLinePerRow() =>
        Assert.Equal("Name,Status\r\n\"Khan, Ali\",Present\r\n", Csv.Write(["Name", "Status"], [["Khan, Ali", "Present"]]));

    [DatabaseFact]
    public async Task AdministratorsOpenTheAnnouncementAndExportPages()
    {
        using var client = application.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await using var scope = application.Services.CreateAsyncScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        if (!await roles.RoleExistsAsync(PortalRoles.Admin)) Assert.True((await roles.CreateAsync(new IdentityRole(PortalRoles.Admin))).Succeeded);
        var email = $"notice-admin-{Guid.NewGuid():N}@example.test";
        var password = $"Test!{Guid.NewGuid():N}9a";
        var user = new ApplicationUser { FullName = "Notice Test Admin", Email = email, UserName = email };
        Assert.True((await users.CreateAsync(user, password)).Succeeded);
        try
        {
            Assert.True((await users.AddToRoleAsync(user, PortalRoles.Admin)).Succeeded);
            var form = await client.GetStringAsync("/login/admin");
            using var login = await client.PostAsync("/login/admin", new FormUrlEncodedContent(
            [
                new("__RequestVerificationToken", HiddenInput(form, "__RequestVerificationToken")),
                new("_handler", HiddenInput(form, "_handler")),
                new("Input.Email", email),
                new("Input.Password", password)
            ]));
            Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

            var compose = await client.GetStringAsync("/admin/announcements");
            Assert.Contains("New announcement", compose);
            Assert.Contains("href=\"/admin/announcements\"", compose);
            Assert.DoesNotContain("class=\"role-tabs\"", compose);
            Assert.Contains("Export attendance", await client.GetStringAsync("/admin/attendance"));
            Assert.Contains("News from the transport office", await client.GetStringAsync("/announcements"));

            using var csv = await client.GetAsync("/admin/attendance/export?from=2026-12-01&to=2026-12-31");
            Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
            Assert.Equal("text/csv", csv.Content.Headers.ContentType?.MediaType);
            Assert.Equal("transitx-attendance-2026-12-01-to-2026-12-31.csv", csv.Content.Headers.ContentDisposition?.FileNameStar ?? csv.Content.Headers.ContentDisposition?.FileName);
            var bytes = await csv.Content.ReadAsByteArrayAsync();
            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
            Assert.StartsWith("Date,Departure,Route", System.Text.Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3));
            using var backwards = await client.GetAsync("/admin/attendance/export?from=2026-12-31&to=2026-12-01");
            Assert.Equal(HttpStatusCode.BadRequest, backwards.StatusCode);
            using var wrongRole = await client.GetAsync("/student/attendance/export");
            Assert.NotEqual(HttpStatusCode.OK, wrongRole.StatusCode);
        }
        finally
        {
            Assert.True((await users.DeleteAsync(user)).Succeeded);
        }
    }

    [DatabaseFact]
    public async Task AnnouncementsReachTheirAudienceOnly()
    {
        await using var session = await AdminTestSession.CreateAsync(application.Services);
        var db = session.Database;
        var token = Guid.NewGuid().ToString("N");
        var routeA = new TransportRoute { RouteName = $"Notice route A {token}", StartPoint = "Campus", EndPoint = "North" };
        var routeB = new TransportRoute { RouteName = $"Notice route B {token}", StartPoint = "Campus", EndPoint = "South" };
        var closed = new TransportRoute { RouteName = $"Notice closed {token}", StartPoint = "Campus", EndPoint = "East", IsActive = false };
        db.Routes.AddRange(routeA, routeB, closed);
        await db.SaveChangesAsync();
        var emails = Enumerable.Range(0, 4).Select(index => $"notice-{index}-{token}@example.test").ToArray();
        var provision = new AccountProvisioning(session.Access, session.Scopes);
        var created = new List<int>();
        try
        {
            for (var index = 0; index < emails.Length; index++)
            {
                var isDriver = index >= 2;
                Assert.Empty(await provision.CreateAsync(new AccountInput
                {
                    Role = isDriver ? PortalRoles.Driver : PortalRoles.Student, FullName = $"Notice member {index}", Email = emails[index],
                    Password = $"Test!{Guid.NewGuid():N}9a", LicenseNumber = $"N{index}-{token}",
                    RegistrationNumber = isDriver ? null : TestData.Registration(token, index),
                    RouteId = index == 1 ? routeB.Id : routeA.Id, Department = "Computing", Semester = 2
                }));
            }

            var riderA = await db.Students.AsNoTracking().Include(record => record.User).SingleAsync(record => record.User.Email == emails[0]);
            var riderB = await db.Students.AsNoTracking().Include(record => record.User).SingleAsync(record => record.User.Email == emails[1]);
            var driverA = await db.Drivers.AsNoTracking().Include(record => record.User).SingleAsync(record => record.User.Email == emails[2]);
            var spare = await db.Drivers.AsNoTracking().Include(record => record.User).SingleAsync(record => record.User.Email == emails[3]);
            await db.Drivers.Where(record => record.Id == driverA.Id).ExecuteUpdateAsync(update => update.SetProperty(record => record.RouteId, routeA.Id));

            var admin = new AnnouncementService(session.Access, session.Contexts);
            var forRiderA = new AnnouncementService(await session.AccessForAsync(riderA.User), session.Contexts);
            var forRiderB = new AnnouncementService(await session.AccessForAsync(riderB.User), session.Contexts);
            var forDriverA = new AnnouncementService(await session.AccessForAsync(driverA.User), session.Contexts);
            var forSpare = new AnnouncementService(await session.AccessForAsync(spare.User), session.Contexts);

            Assert.Contains(await admin.ListRoutesAsync(), route => route.Id == routeA.Id);
            Assert.DoesNotContain(await admin.ListRoutesAsync(), route => route.Id == closed.Id);
            Assert.NotEmpty((await admin.PublishAsync(new AnnouncementInput { Title = " ", Body = "Body" })).Errors);
            Assert.NotEmpty((await admin.PublishAsync(new AnnouncementInput { Title = "Title", Body = "Body", Audience = AnnouncementAudience.Route })).Errors);
            Assert.NotEmpty((await admin.PublishAsync(new AnnouncementInput
            {
                Title = "Title", Body = "Body", Audience = AnnouncementAudience.Route, RouteId = closed.Id
            })).Errors);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => forRiderA.PublishAsync(new AnnouncementInput { Title = "Title", Body = "Body" }));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => forDriverA.DeleteAsync(1));

            // Publishing to one route notifies its riders and driver in the same transaction.
            var published = await admin.PublishAsync(new AnnouncementInput
            {
                Title = $"Route A delay {token}", Body = "The bus leaves 15 minutes late.", Audience = AnnouncementAudience.Route, RouteId = routeA.Id
            });
            Assert.Empty(published.Errors);
            Assert.Equal(2, published.Recipients);
            var notified = await db.Notifications.AsNoTracking().Where(notice => notice.Title == $"Route A delay {token}")
                .Select(notice => new { notice.UserId, notice.Kind, notice.Link }).ToListAsync();
            Assert.Equal(new[] { driverA.UserId, riderA.UserId }.Order(), notified.Select(notice => notice.UserId).Order());
            Assert.All(notified, notice => Assert.Equal((NotificationKinds.Announcement, AnnouncementService.Link), (notice.Kind, notice.Link)));
            var routeNotice = await db.Announcements.AsNoTracking().SingleAsync(item => item.Title == $"Route A delay {token}");
            created.Add(routeNotice.Id);

            // Broadcasts are inserted directly so the test never notifies real members.
            var everyone = new Announcement { Title = $"Everyone {token}", Body = "Body", Audience = AnnouncementAudience.Everyone };
            var students = new Announcement { Title = $"Students {token}", Body = "Body", Audience = AnnouncementAudience.Students };
            var drivers = new Announcement { Title = $"Drivers {token}", Body = "Body", Audience = AnnouncementAudience.Drivers };
            var otherRoute = new Announcement { Title = $"Route B {token}", Body = "Body", Audience = AnnouncementAudience.Route, RouteId = routeB.Id };
            await using (var direct = await session.Contexts.CreateDbContextAsync())
            {
                direct.Announcements.AddRange(everyone, students, drivers, otherRoute);
                await direct.SaveChangesAsync();
                direct.Announcements.Add(new Announcement { Title = "No route", Body = "Body", Audience = AnnouncementAudience.Route });
                await Assert.ThrowsAsync<DbUpdateException>(() => direct.SaveChangesAsync());
            }

            created.AddRange([everyone.Id, students.Id, drivers.Id, otherRoute.Id]);

            async Task<string[]> Seen(AnnouncementService service) =>
                [.. (await service.ListAsync()).Where(item => item.Title.EndsWith(token, StringComparison.Ordinal)).Select(item => item.Title.Split(' ')[0])];
            Assert.Equal(["Everyone", "Route", "Students"], (await Seen(forRiderA)).Order());
            Assert.Equal(["Everyone", "Route", "Students"], (await Seen(forRiderB)).Order());
            Assert.Contains((await forRiderB.ListAsync()), item => item.Title == $"Route B {token}");
            Assert.Equal(["Drivers", "Everyone", "Route"], (await Seen(forDriverA)).Order());
            Assert.Equal(["Drivers", "Everyone"], (await Seen(forSpare)).Order());
            Assert.Equal(5, (await Seen(admin)).Length);
            Assert.Equal($"Route B {token}", (await forRiderB.LatestAsync(TimeSpan.FromDays(1)))?.Title);
            Assert.Equal($"{routeA.RouteName} riders and driver", (await forRiderA.ListAsync()).First(item => item.Id == routeNotice.Id).AudienceLabel);

            Assert.True(await admin.DeleteAsync(routeNotice.Id));
            Assert.False(await admin.DeleteAsync(routeNotice.Id));
            Assert.DoesNotContain("Route", await Seen(forDriverA));
        }
        finally
        {
            await db.Announcements.Where(item => created.Contains(item.Id) || item.RouteId == routeA.Id || item.RouteId == routeB.Id).ExecuteDeleteAsync();
            foreach (var email in emails)
            {
                var user = await session.Users.FindByEmailAsync(email);
                if (user is null) continue;
                await db.Drivers.Where(record => record.UserId == user.Id).ExecuteDeleteAsync();
                await db.Students.Where(record => record.UserId == user.Id).ExecuteDeleteAsync();
                Assert.True((await session.Users.DeleteAsync(user)).Succeeded);
            }

            await db.Routes.Where(route => route.Id == routeA.Id || route.Id == routeB.Id || route.Id == closed.Id).ExecuteDeleteAsync();
        }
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
