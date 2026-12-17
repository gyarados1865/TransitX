using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using TrackSure.AU.Authorization;
using TrackSure.AU.Models;
using TrackSure.AU.Services;
using TrackSure.AU.ViewModels;
using Xunit;

namespace TrackSure.AU.Tests;

[Collection("Portal workflow tests")]
public sealed class RoleDashboardTests(WebApplicationFactory<Program> application) : IClassFixture<WebApplicationFactory<Program>>
{
    [DatabaseFact]
    public async Task DriverAndStudentDashboardsShowTheirOwnTransport()
    {
        await using var session = await AdminTestSession.CreateAsync(application.Services);
        var db = session.Database;
        var token = Guid.NewGuid().ToString("N");
        var route = new TransportRoute { RouteName = $"Dashboard route {token}", StartPoint = "Campus", EndPoint = "Station" };
        var bus = new Bus { RegistrationNumber = token, Model = "Dashboard test bus", Capacity = 32 };
        db.AddRange(route, bus);
        await db.SaveChangesAsync();
        var driverEmail = $"dashboard-driver-{token}@example.test";
        var studentEmail = $"dashboard-student-{token}@example.test";
        var clock = new TransportClock(TimeProvider.System, TimeZoneInfo.FindSystemTimeZoneById("Asia/Karachi"));
        var provisioning = new AccountProvisioning(session.Access, session.Scopes);
        try
        {
            Assert.Empty(await provisioning.CreateAsync(new AccountInput
            {
                Role = PortalRoles.Driver, FullName = "Dashboard test driver", Email = driverEmail,
                Password = $"Test!{Guid.NewGuid():N}9a", LicenseNumber = token
            }));
            Assert.Empty(await provisioning.CreateAsync(new AccountInput
            {
                Role = PortalRoles.Student, FullName = "Dashboard test student", Email = studentEmail,
                Password = $"Test!{Guid.NewGuid():N}9a", RegistrationNumber = token, Department = "Computing", Semester = 4, RouteId = route.Id
            }));
            var driver = await db.Drivers.AsNoTracking().Include(item => item.User).SingleAsync(item => item.User.Email == driverEmail);
            var student = await db.Students.AsNoTracking().Include(item => item.User).SingleAsync(item => item.User.Email == studentEmail);
            db.RouteStops.Add(new RouteStop { RouteId = route.Id, StopName = "Campus gate", StopOrder = 1 });
            db.Schedules.Add(new Schedule
            {
                RouteId = route.Id, DepartureTime = new(8, 0), ExpectedArrivalTime = new(9, 0), OperatingDays = OperatingDays.Monday
            });
            var trip = new Trip
            {
                RouteId = route.Id, BusId = bus.Id, DriverId = driver.Id,
                TripDate = DateOnly.FromDateTime(clock.Now.DateTime.AddDays(1)), StartTime = new(8, 0), EndTime = new(9, 0)
            };
            db.Trips.Add(trip);
            await db.SaveChangesAsync();

            var driverAccess = await session.AccessForAsync(driver.User);
            var forDriver = new RoleDashboardService(driverAccess, session.Contexts, clock, new AttendanceService(driverAccess, session.Contexts));
            var driverView = await forDriver.GetDriverAsync();
            Assert.NotNull(driverView);
            Assert.Equal(trip.Id, driverView.Trips.Upcoming?.Id);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => forDriver.GetStudentAsync());

            var studentAccess = await session.AccessForAsync(student.User);
            var forStudent = new RoleDashboardService(studentAccess, session.Contexts, clock, new AttendanceService(studentAccess, session.Contexts));
            var studentView = await forStudent.GetStudentAsync();
            Assert.NotNull(studentView);
            Assert.Equal(studentEmail, studentView.Profile.Email);
            Assert.Equal("Campus gate", Assert.Single(studentView.Stops).Name);
            Assert.Equal(OperatingDays.Monday, Assert.Single(studentView.Schedules).Days);
            Assert.Equal(trip.Id, studentView.Trips.Upcoming?.Id);
            Assert.Null(studentView.Attendance.Rate);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => forStudent.GetDriverAsync());
            await db.Trips.Where(item => item.Id == trip.Id).ExecuteUpdateAsync(
                update => update.SetProperty(item => item.Status, TripStatus.Completed));
            Assert.Equal(trip.Id, (await forStudent.GetStudentAsync())?.Trips.Recent?.Id);
        }
        finally
        {
            await db.Trips.Where(trip => trip.RouteId == route.Id).ExecuteDeleteAsync();
            await db.RouteStops.Where(stop => stop.RouteId == route.Id).ExecuteDeleteAsync();
            await db.Schedules.Where(schedule => schedule.RouteId == route.Id).ExecuteDeleteAsync();
            foreach (var email in new[] { studentEmail, driverEmail })
            {
                var user = await session.Users.FindByEmailAsync(email);
                if (user is null) continue;
                await db.Students.Where(student => student.UserId == user.Id).ExecuteDeleteAsync();
                await db.Drivers.Where(driver => driver.UserId == user.Id).ExecuteDeleteAsync();
                Assert.True((await session.Users.DeleteAsync(user)).Succeeded);
            }
            await db.Routes.Where(item => item.Id == route.Id).ExecuteDeleteAsync();
            await db.Buses.Where(item => item.Id == bus.Id).ExecuteDeleteAsync();
        }
    }
}
