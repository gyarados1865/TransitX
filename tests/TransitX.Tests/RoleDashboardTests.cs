using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using TransitX.Authorization;
using TransitX.Models;
using TransitX.Services;
using TransitX.ViewModels;
using Xunit;

namespace TransitX.Tests;

[Collection("Portal workflow tests")]
public sealed class RoleDashboardTests(WebApplicationFactory<Program> application) : IClassFixture<WebApplicationFactory<Program>>
{
    [DatabaseFact]
    public async Task DriverAndStudentDashboardsShowTheirOwnTransport()
    {
        await using var session = await AdminTestSession.CreateAsync(application.Services);
        var db = session.Database;
        var token = Guid.NewGuid().ToString("N");
        var registration = TestData.Registration(token);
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
                Password = $"Test!{Guid.NewGuid():N}9a", RegistrationNumber = registration, Department = "Computing", Semester = 4, RouteId = route.Id
            }));
            var driver = await db.Drivers.AsNoTracking().Include(item => item.User).SingleAsync(item => item.User.Email == driverEmail);
            var student = await db.Students.AsNoTracking().Include(item => item.User).SingleAsync(item => item.User.Email == studentEmail);
            var gate = new RouteStop { RouteId = route.Id, StopName = "Campus gate", StopOrder = 1 };
            db.RouteStops.Add(gate);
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
            Assert.Null((await forDriver.GetDriverRidersAsync())?.RouteId);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => forDriver.GetStudentTripsAsync());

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
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => forStudent.GetDriverRidersAsync());
            var trips = await forStudent.GetStudentTripsAsync();
            Assert.NotNull(trips);
            Assert.Equal(route.RouteName, trips.Route);
            Assert.Equal(trip.Id, Assert.Single(trips.Upcoming).Id);
            Assert.Empty(trips.Recent);

            await db.Trips.Where(item => item.Id == trip.Id).ExecuteUpdateAsync(
                update => update.SetProperty(item => item.Status, TripStatus.Completed));
            Assert.Equal(trip.Id, (await forStudent.GetStudentAsync())?.Trips.Recent?.Id);
            trips = await forStudent.GetStudentTripsAsync();
            Assert.Empty(trips!.Upcoming);
            Assert.Equal(AttendanceStatus.Unmarked, Assert.Single(trips.Recent).Mark);
            // A separate context, so the cleanup's direct deletes never meet a tracked copy.
            await using (var direct = await session.Contexts.CreateDbContextAsync())
            {
                direct.TripStudents.Add(new TripStudent { TripId = trip.Id, StudentId = student.Id });
                direct.Attendance.Add(new Attendance
                {
                    StudentId = student.Id, TripId = trip.Id, AttendanceDate = trip.TripDate, Status = AttendanceStatus.Present,
                    MarkedByDriverId = driver.Id, MarkedByUserId = driver.UserId
                });
                await direct.SaveChangesAsync();
            }

            Assert.Equal(AttendanceStatus.Present, Assert.Single((await forStudent.GetStudentTripsAsync())!.Recent).Mark);

            // CSV exports: the register for administrators and a student's own history, checked against the request's user.
            var export = new AttendanceExport(session.Access, session.Contexts);
            var register = await export.ForAdminAsync(session.Principal, trip.TripDate, trip.TripDate);
            Assert.StartsWith("Date,Departure,Route,Bus,Driver,Student,Registration number", register);
            Assert.Contains($"{trip.TripDate:yyyy-MM-dd},8:00 AM,Dashboard route {token},{token},Dashboard test driver,Dashboard test student,{token.ToUpperInvariant()},Computing,Present", register);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => export.ForAdminAsync(session.Principal, trip.TripDate, trip.TripDate.AddDays(400)));
            var studentPrincipal = await session.PrincipalForAsync(student.User);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => export.ForAdminAsync(studentPrincipal, trip.TripDate, trip.TripDate));
            var own = await export.ForStudentAsync(studentPrincipal);
            Assert.Equal(2, own.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
            Assert.Contains($"Dashboard route {token},{token},Present", own);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await export.ForStudentAsync(await session.PrincipalForAsync(driver.User)));

            // Riders are grouped by the stop each student boards at, without home locations or contact details.
            await db.Drivers.Where(item => item.Id == driver.Id).ExecuteUpdateAsync(update => update.SetProperty(item => item.RouteId, route.Id));
            await db.Students.Where(item => item.Id == student.Id).ExecuteUpdateAsync(update => update.SetProperty(item => item.StopId, gate.Id));
            var riders = await forDriver.GetDriverRidersAsync();
            Assert.Equal(route.Id, riders?.RouteId);
            var rider = Assert.Single(riders!.Riders);
            Assert.Equal(("Dashboard test student", token.ToUpperInvariant(), gate.Id), (rider.Name, rider.Registration, rider.StopId));
        }
        finally
        {
            await db.Attendance.Where(mark => mark.Trip.RouteId == route.Id).ExecuteDeleteAsync();
            await db.TripStudents.Where(rider => rider.Trip.RouteId == route.Id).ExecuteDeleteAsync();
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
