using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using TransitX.Authorization;
using TransitX.Models;
using TransitX.Services;
using TransitX.ViewModels;
using Xunit;

namespace TransitX.Tests;

[Collection("Portal workflow tests")]
public sealed class AdminDeletionTests(WebApplicationFactory<Program> application) : IClassFixture<WebApplicationFactory<Program>>
{
    [DatabaseFact]
    public async Task TheOfficeDeletesDriversAndStudentsAndPassesBusesOn()
    {
        await using var session = await AdminTestSession.CreateAsync(application.Services);
        var provisioning = new AccountProvisioning(session.Access, session.Scopes);
        var drivers = new DriverManagement(session.Access, session.Contexts, session.Scopes);
        var students = new StudentManagement(session.Access, session.Contexts, session.Scopes);
        var db = session.Database;
        var token = Guid.NewGuid().ToString("N");
        var bus = new Bus { RegistrationNumber = $"D-{token}", Model = "Deletion test bus", Capacity = 30 };
        var otherRoute = new TransportRoute { RouteName = $"Deletion other route {token}", StartPoint = "Saddar", EndPoint = "Air University" };
        db.AddRange(bus, otherRoute);
        await db.SaveChangesAsync();
        var leavingEmail = $"delete-driver-{token}@example.test";
        var waitingEmail = $"delete-waiting-{token}@example.test";
        var studentEmail = $"delete-student-{token}@example.test";
        int? ownRouteId = null;

        try
        {
            foreach (var (email, role, number, index) in new[]
            {
                (leavingEmail, PortalRoles.Driver, $"DL-{token}", 0),
                (waitingEmail, PortalRoles.Driver, $"DW-{token}", 1),
                (studentEmail, PortalRoles.Student, $"DS-{token}", 2)
            })
            {
                Assert.Empty(await provisioning.CreateAsync(new AccountInput
                {
                    Role = role, FullName = "Deletion test user", Email = email, Password = $"Test!{Guid.NewGuid():N}9a",
                    LicenseNumber = number, RegistrationNumber = role == PortalRoles.Student ? TestData.Registration(token, index) : null,
                    RouteId = otherRoute.Id, Department = "Computing", Semester = 4
                }));
            }

            var leaving = await db.Drivers.AsNoTracking().Include(driver => driver.User).SingleAsync(driver => driver.User.Email == leavingEmail);
            var waiting = await db.Drivers.AsNoTracking().Include(driver => driver.User).SingleAsync(driver => driver.User.Email == waitingEmail);
            var student = await db.Students.AsNoTracking().Include(record => record.User).SingleAsync(record => record.User.Email == studentEmail);
            Assert.Equal((bus.Id, (int?)null), (leaving.BusId, waiting.BusId));

            // The leaving driver has planned a route with a schedule and asked for a trip.
            var ownRoute = new TransportRoute
            {
                RouteName = $"Deletion own route {token}", StartPoint = "G-9", EndPoint = "Air University",
                Approval = ApprovalStatus.Draft, IsActive = false
            };
            ownRoute.Stops.Add(new RouteStop { StopName = "G-9 Markaz", StopOrder = 1 });
            db.Routes.Add(ownRoute);
            await db.SaveChangesAsync();
            ownRouteId = ownRoute.Id;
            await db.Drivers.Where(driver => driver.Id == leaving.Id).ExecuteUpdateAsync(update => update.SetProperty(driver => driver.RouteId, ownRoute.Id));
            db.Schedules.Add(new Schedule
            {
                RouteId = ownRoute.Id, DepartureTime = new(7, 0), ExpectedArrivalTime = new(7, 40), OperatingDays = OperatingDays.Monday,
                IsActive = false, Approval = ApprovalStatus.Pending
            });
            var request = new Trip
            {
                BusId = bus.Id, DriverId = leaving.Id, RouteId = ownRoute.Id, TripDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(9)),
                StartTime = new(7, 0), EndTime = new(7, 40), Approval = ApprovalStatus.Approved
            };
            db.Trips.Add(request);
            await db.SaveChangesAsync();

            // Only the office deletes, and not while a student rides the route or an approved trip is coming.
            var driverAccess = await session.AccessForAsync(leaving.User);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new DriverManagement(driverAccess, session.Contexts, session.Scopes).DeleteAsync(leaving.Id));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new StudentManagement(driverAccess, session.Contexts, session.Scopes).DeleteAsync(student.Id));
            Assert.Contains("approved upcoming trips", Assert.Single(await drivers.DeleteAsync(leaving.Id)));
            await db.Trips.Where(trip => trip.Id == request.Id).ExecuteUpdateAsync(update => update.SetProperty(trip => trip.Approval, ApprovalStatus.Pending));
            await db.Students.Where(record => record.Id == student.Id).ExecuteUpdateAsync(update => update.SetProperty(record => record.RouteId, ownRoute.Id));
            Assert.Contains("student rides", Assert.Single(await drivers.DeleteAsync(leaving.Id)));
            await db.Students.Where(record => record.Id == student.Id).ExecuteUpdateAsync(update => update.SetProperty(record => record.RouteId, otherRoute.Id));

            // Deleting the driver removes their requests and route, and their bus goes to the driver who was waiting.
            Assert.Empty(await drivers.DeleteAsync(leaving.Id));
            Assert.Null(await session.Users.FindByEmailAsync(leavingEmail));
            Assert.False(await db.Routes.AnyAsync(route => route.Id == ownRoute.Id));
            Assert.False(await db.Schedules.AnyAsync(schedule => schedule.RouteId == ownRoute.Id));
            Assert.False(await db.Trips.AnyAsync(trip => trip.Id == request.Id));
            Assert.Equal(bus.Id, await db.Drivers.Where(driver => driver.Id == waiting.Id).Select(driver => driver.BusId).SingleAsync());
            Assert.Equal("Bus assigned", await db.Notifications.Where(notice => notice.UserId == waiting.UserId)
                .OrderByDescending(notice => notice.Id).Select(notice => notice.Title).FirstAsync());

            // A student is deleted with their boarding-list entries and attendance; the trip itself stays.
            var ridden = new Trip
            {
                BusId = bus.Id, DriverId = waiting.Id, RouteId = otherRoute.Id, TripDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-2)),
                StartTime = new(7, 0), EndTime = new(7, 40), Status = TripStatus.Completed
            };
            db.Trips.Add(ridden);
            await db.SaveChangesAsync();
            db.TripStudents.Add(new TripStudent { TripId = ridden.Id, StudentId = student.Id });
            db.Attendance.Add(new Attendance
            {
                TripId = ridden.Id, StudentId = student.Id, AttendanceDate = ridden.TripDate, Status = AttendanceStatus.Present,
                MarkedByUserId = waiting.UserId, MarkedByDriverId = waiting.Id
            });
            await db.SaveChangesAsync();
            Assert.Contains("history", Assert.Single(await drivers.DeleteAsync(waiting.Id)));
            Assert.Empty(await students.DeleteAsync(student.Id));
            Assert.Null(await session.Users.FindByEmailAsync(studentEmail));
            Assert.False(await db.Attendance.AnyAsync(record => record.TripId == ridden.Id));
            Assert.False(await db.TripStudents.AnyAsync(entry => entry.TripId == ridden.Id));
            Assert.True(await db.Trips.AnyAsync(trip => trip.Id == ridden.Id));
            Assert.NotEmpty(await students.DeleteAsync(student.Id));
        }
        finally
        {
            // Rows added through this context were since deleted in bulk; forget them so account deletion saves cleanly.
            db.ChangeTracker.Clear();
            await db.Trips.Where(trip => trip.RouteId == otherRoute.Id || trip.RouteId == ownRouteId).ExecuteDeleteAsync();
            foreach (var email in new[] { leavingEmail, waitingEmail, studentEmail })
            {
                var user = await session.Users.FindByEmailAsync(email);
                if (user is null) continue;
                await db.Attendance.Where(record => record.Student.UserId == user.Id).ExecuteDeleteAsync();
                await db.Drivers.Where(record => record.UserId == user.Id).ExecuteDeleteAsync();
                await db.Students.Where(record => record.UserId == user.Id).ExecuteDeleteAsync();
                Assert.True((await session.Users.DeleteAsync(user)).Succeeded);
            }

            await db.Schedules.Where(schedule => schedule.RouteId == ownRouteId).ExecuteDeleteAsync();
            await db.RouteStops.Where(stop => stop.RouteId == ownRouteId).ExecuteDeleteAsync();
            await db.Routes.Where(route => route.Id == otherRoute.Id || route.Id == ownRouteId).ExecuteDeleteAsync();
            await db.Buses.Where(record => record.Id == bus.Id).ExecuteDeleteAsync();
        }
    }
}
