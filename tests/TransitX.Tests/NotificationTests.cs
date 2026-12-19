using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TransitX.Authorization;
using TransitX.Models;
using TransitX.Services;
using TransitX.ViewModels;
using Xunit;

namespace TransitX.Tests;

[Collection("Portal workflow tests")]
public sealed class NotificationTests(WebApplicationFactory<Program> application) : IClassFixture<WebApplicationFactory<Program>>
{
    [Theory]
    [InlineData("/notifications")]
    [InlineData("/account/notifications/summary")]
    public async Task AnonymousVisitorsCannotReadNotifications(string path)
    {
        using var client = application.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/login?", response.Headers.Location?.ToString());
    }

    [Theory]
    [InlineData(0, "Just now")]
    [InlineData(5, "5 min ago")]
    [InlineData(150, "2 h ago")]
    [InlineData(1500, "Yesterday")]
    [InlineData(4400, "3 days ago")]
    public void TimesAreShownRelativeToNow(int minutes, string expected)
    {
        var now = new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.FromHours(5));
        Assert.Equal(expected, NotificationService.Ago(now.AddMinutes(-minutes), now));
    }

    [DatabaseFact]
    public async Task TripAndAttendanceEventsNotifyTheRightMembers()
    {
        await using var session = await AdminTestSession.CreateAsync(application.Services);
        await using var scope = application.Services.CreateAsyncScope();
        var signIn = scope.ServiceProvider.GetRequiredService<SignInManager<ApplicationUser>>();
        var notifications = new NotificationService(session.Contexts, scope.ServiceProvider.GetRequiredService<IOptions<IdentityOptions>>());
        var db = session.Database;
        var token = Guid.NewGuid().ToString("N");
        var route = new TransportRoute { RouteName = $"Notice route {token}", StartPoint = "Campus", EndPoint = "Station" };
        var bus = new Bus { RegistrationNumber = $"N-{token}", Model = "Notice test bus", Capacity = 40 };
        db.AddRange(route, bus);
        await db.SaveChangesAsync();
        var driverEmail = $"notice-driver-{token}@example.test";
        var riderEmail = $"notice-rider-{token}@example.test";
        var quietEmail = $"notice-quiet-{token}@example.test";
        var provision = new AccountProvisioning(session.Access, session.Scopes);

        try
        {
            foreach (var (email, role, number, index) in new[]
            {
                (driverEmail, PortalRoles.Driver, $"ND-{token}", 0),
                (riderEmail, PortalRoles.Student, $"NR-{token}", 1),
                (quietEmail, PortalRoles.Student, $"NQ-{token}", 2)
            })
            {
                Assert.Empty(await provision.CreateAsync(new AccountInput
                {
                    Role = role, FullName = "Notice test user", Email = email, Password = $"Test!{Guid.NewGuid():N}9a",
                    LicenseNumber = number, RegistrationNumber = role == PortalRoles.Student ? TestData.Registration(token, index) : null,
                    RouteId = route.Id, Department = "Computing", Semester = 2
                }));
            }

            var driver = await db.Drivers.AsNoTracking().Include(record => record.User).SingleAsync(record => record.User.Email == driverEmail);
            var rider = await db.Students.AsNoTracking().Include(record => record.User).SingleAsync(record => record.User.Email == riderEmail);
            var quiet = await db.Students.AsNoTracking().Include(record => record.User).SingleAsync(record => record.User.Email == quietEmail);
            var driverPrincipal = await signIn.CreateUserPrincipalAsync(driver.User);
            var riderPrincipal = await signIn.CreateUserPrincipalAsync(rider.User);
            var quietPrincipal = await signIn.CreateUserPrincipalAsync(quiet.User);

            await notifications.SetMutedAsync(quietPrincipal, NotificationMute.Trip | (NotificationMute)64);
            Assert.Equal(NotificationMute.Trip, await notifications.GetMutedAsync(quietPrincipal));

            var date = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(12));
            var clock = application.Services.GetRequiredService<TransportClock>();
            var admin = new TripManagement(session.Access, session.Contexts, clock);
            await using (var requests = await session.Contexts.CreateDbContextAsync())
            {
                requests.Trips.Add(new Trip
                {
                    BusId = bus.Id, DriverId = driver.Id, RouteId = route.Id, TripDate = date, StartTime = new(7, 30), EndTime = new(8, 15),
                    Approval = ApprovalStatus.Pending, SubmittedAt = DateTimeOffset.UtcNow
                });
                await requests.SaveChangesAsync();
            }

            var tripId = await db.Trips.Where(trip => trip.RouteId == route.Id).Select(trip => trip.Id).SingleAsync();
            Assert.Equal(0, (await notifications.GetSummaryAsync(riderPrincipal)).Unread);
            Assert.Empty(await admin.ApproveAsync(tripId));

            Assert.Equal("Trip approved", (await LatestAsync(driverPrincipal)).Title);
            Assert.Contains("7:30 AM", (await LatestAsync(driverPrincipal)).Body);
            Assert.Equal("New trip on your route", (await LatestAsync(riderPrincipal)).Title);
            Assert.Contains($"Notice route {token}", (await LatestAsync(riderPrincipal)).Body);
            Assert.Equal(0, (await notifications.GetSummaryAsync(quietPrincipal)).Unread);

            var driverAccess = await session.AccessForAsync(driver.User);
            var driverTrips = new TripManagement(driverAccess, session.Contexts, clock);
            Assert.Empty(await driverTrips.StartAsync(tripId));
            Assert.Equal("Your bus is on the way", (await LatestAsync(riderPrincipal)).Title);
            Assert.Equal(0, (await notifications.GetSummaryAsync(quietPrincipal)).Unread);

            var recording = new AttendanceService(driverAccess, session.Contexts);
            Assert.Empty(await recording.SaveAsync(tripId,
            [
                new(rider.Id, AttendanceStatus.Unmarked, AttendanceStatus.Present),
                new(quiet.Id, AttendanceStatus.Unmarked, AttendanceStatus.Absent)
            ]));
            Assert.Equal("Marked Present", (await LatestAsync(riderPrincipal)).Title);
            var absentNotice = await LatestAsync(quietPrincipal);
            Assert.Equal(("Marked Absent", "/student/attendance"), (absentNotice.Title, absentNotice.Link));

            var riderSummary = await notifications.GetSummaryAsync(riderPrincipal);
            Assert.Equal(3, riderSummary.Unread);
            Assert.Null(await notifications.OpenAsync(riderPrincipal, absentNotice.Id));
            Assert.False((await LatestAsync(quietPrincipal)).IsRead);
            Assert.Equal("/student/attendance", await notifications.OpenAsync(quietPrincipal, absentNotice.Id));
            Assert.True((await LatestAsync(quietPrincipal)).IsRead);

            Assert.Equal(3, await notifications.MarkAllReadAsync(riderPrincipal));
            Assert.Equal(0, (await notifications.GetSummaryAsync(riderPrincipal)).Unread);
            Assert.Empty((await notifications.ListAsync(riderPrincipal, unreadOnly: true, 1)).Items);
            Assert.Equal(3, await notifications.ClearReadAsync(riderPrincipal));
            Assert.Empty((await notifications.GetSummaryAsync(riderPrincipal)).Latest);

            Assert.Empty(await driverTrips.CompleteAsync(tripId));
            Assert.Equal("Trip completed", (await LatestAsync(riderPrincipal)).Title);

            await using var direct = await session.Contexts.CreateDbContextAsync();
            foreach (var link in new[] { "//evil.example", "/\\evil.example", "https://evil.example" })
            {
                direct.Notifications.Add(new Notification
                {
                    UserId = rider.UserId, Kind = NotificationKinds.Account, Title = "Bad link", Body = "Rejected", Link = link,
                    CreatedAt = DateTimeOffset.UtcNow
                });
                await Assert.ThrowsAsync<DbUpdateException>(() => direct.SaveChangesAsync());
                direct.ChangeTracker.Clear();
            }

            var stranger = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, rider.UserId)], "Test"));
            Assert.Equal(0, (await notifications.GetSummaryAsync(stranger)).Unread);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => notifications.MarkAllReadAsync(stranger));
        }
        finally
        {
            var tripIds = await db.Trips.Where(trip => trip.RouteId == route.Id).Select(trip => trip.Id).ToListAsync();
            await db.Attendance.Where(record => tripIds.Contains(record.TripId)).ExecuteDeleteAsync();
            await db.TripStudents.Where(record => tripIds.Contains(record.TripId)).ExecuteDeleteAsync();
            await db.Trips.Where(trip => tripIds.Contains(trip.Id)).ExecuteDeleteAsync();
            foreach (var email in new[] { driverEmail, riderEmail, quietEmail })
            {
                var user = await session.Users.FindByEmailAsync(email);
                if (user is null) continue;
                await db.Drivers.Where(record => record.UserId == user.Id).ExecuteDeleteAsync();
                await db.Students.Where(record => record.UserId == user.Id).ExecuteDeleteAsync();
                Assert.True((await session.Users.DeleteAsync(user)).Succeeded);
            }
            await db.Buses.Where(record => record.Id == bus.Id).ExecuteDeleteAsync();
            await db.Routes.Where(record => record.Id == route.Id).ExecuteDeleteAsync();
        }

        async Task<NotificationItem> LatestAsync(ClaimsPrincipal principal) =>
            (await notifications.GetSummaryAsync(principal)).Latest[0];
    }
}
