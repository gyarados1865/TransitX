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
public sealed class AttendanceTests(WebApplicationFactory<Program> application) : IClassFixture<WebApplicationFactory<Program>>
{
    [DatabaseFact]
    public async Task AttendanceUsesOriginalRosterAndKeepsStudentHistoryPrivate()
    {
        await using var session = await AdminTestSession.CreateAsync(application.Services);
        var db = session.Database;
        var token = Guid.NewGuid().ToString("N");
        var route = new TransportRoute { RouteName = $"Attendance route {token}", StartPoint = "Campus", EndPoint = "Station" };
        var otherRoute = new TransportRoute { RouteName = $"Other route {token}", StartPoint = "Campus", EndPoint = "Library" };
        var bus = new Bus { RegistrationNumber = token, Model = "Attendance test bus", Capacity = 40 };
        db.AddRange(route, otherRoute, bus);
        await db.SaveChangesAsync();
        var driverEmail = $"board-driver-{token}@example.test";
        var otherEmail = $"board-other-driver-{token}@example.test";
        var firstEmail = $"board-one-{token}@example.test";
        var secondEmail = $"board-two-{token}@example.test";
        var outsiderEmail = $"board-outside-{token}@example.test";
        var provision = new AccountProvisioning(session.Access, session.Scopes);
        var administrator = new AttendanceService(session.Access, session.Contexts);
        int? tripId = null;

        try
        {
            foreach (var (email, role, number, routeId, index) in new[]
            {
                (driverEmail, PortalRoles.Driver, $"A-{token}", route.Id, 0),
                (otherEmail, PortalRoles.Driver, $"B-{token}", route.Id, 1),
                (firstEmail, PortalRoles.Student, $"C-{token}", route.Id, 2),
                (secondEmail, PortalRoles.Student, $"D-{token}", route.Id, 3),
                (outsiderEmail, PortalRoles.Student, $"E-{token}", otherRoute.Id, 4)
            })
            {
                Assert.Empty(await provision.CreateAsync(new AccountInput
                {
                    Role = role, FullName = "Boarding test user", Email = email, Password = $"Test!{Guid.NewGuid():N}9a",
                    LicenseNumber = number, RegistrationNumber = role == PortalRoles.Student ? TestData.Registration(token, index) : null,
                    RouteId = routeId, Department = "Computing", Semester = 3
                }));
            }

            var driver = await db.Drivers.AsNoTracking().Include(record => record.User).SingleAsync(record => record.User.Email == driverEmail);
            var otherDriver = await db.Drivers.AsNoTracking().Include(record => record.User).SingleAsync(record => record.User.Email == otherEmail);
            var first = await StudentAsync(firstEmail);
            var second = await StudentAsync(secondEmail);
            var outsider = await StudentAsync(outsiderEmail);
            var driverAccess = await session.AccessForAsync(driver.User);
            var recording = new AttendanceService(driverAccess, session.Contexts);
            var otherRecording = new AttendanceService(await session.AccessForAsync(otherDriver.User), session.Contexts);
            var trip = new Trip
            {
                BusId = bus.Id, DriverId = driver.Id, RouteId = route.Id,
                TripDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(10)), StartTime = new(8, 0), EndTime = new(9, 0)
            };
            db.Trips.Add(trip);
            await db.SaveChangesAsync();
            tripId = trip.Id;

            Assert.Null(await otherRecording.GetSheetAsync(trip.Id, false));
            var preview = await recording.GetSheetAsync(trip.Id, false);
            Assert.NotNull(preview);
            Assert.False(preview.CanEdit);
            Assert.Equal(2, preview.Students.Count);
            var present = new AttendanceMark(first.Id, AttendanceStatus.Unmarked, AttendanceStatus.Present);
            var absent = new AttendanceMark(second.Id, AttendanceStatus.Unmarked, AttendanceStatus.Absent);
            Assert.NotEmpty(await recording.SaveAsync(trip.Id, [present, absent]));
            Assert.Empty(await new TripManagement(driverAccess, session.Contexts,
                application.Services.GetRequiredService<TransportClock>()).StartAsync(trip.Id));

            await db.Students.Where(student => student.Id == first.Id).ExecuteUpdateAsync(update => update.SetProperty(student => student.RouteId, otherRoute.Id));
            await db.Students.Where(student => student.Id == outsider.Id).ExecuteUpdateAsync(update => update.SetProperty(student => student.RouteId, route.Id));
            Assert.NotEmpty(await recording.SaveAsync(trip.Id, [present, present]));
            Assert.NotEmpty(await recording.SaveAsync(trip.Id, [present, absent with { StudentId = outsider.Id }]));
            Assert.Empty(await recording.SaveAsync(trip.Id, [present, absent]));
            Assert.Empty(await recording.SaveAsync(trip.Id, [present, absent]));
            Assert.Equal(2, await db.Attendance.CountAsync(record => record.TripId == trip.Id));

            var firstHistory = new AttendanceService(await session.AccessForAsync(first.User), session.Contexts);
            var outsiderHistory = new AttendanceService(await session.AccessForAsync(outsider.User), session.Contexts);
            var report = await firstHistory.GetStudentHistoryAsync(1);
            Assert.Equal(1m, report.Rate);
            Assert.Equal(AttendanceStatus.Present, Assert.Single(report.History.Items).Status);
            Assert.Empty((await outsiderHistory.GetStudentHistoryAsync(1)).History.Items);

            var correction = present with { OriginalStatus = AttendanceStatus.Present, Status = AttendanceStatus.Absent };
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => administrator.SaveAsync(trip.Id, [correction, absent]));
            var officeView = await administrator.GetSheetAsync(trip.Id, true);
            Assert.NotNull(officeView);
            Assert.False(officeView.CanEdit);
            Assert.Equal(2, officeView.Students.Count);
            Assert.Empty(await recording.SaveAsync(trip.Id, [correction, absent]));
            Assert.NotEmpty(await recording.SaveAsync(trip.Id, [present, absent]));
            Assert.Equal(0m, (await firstHistory.GetStudentHistoryAsync(1)).Rate);
        }
        finally
        {
            if (tripId is int id)
            {
                await db.Attendance.Where(record => record.TripId == id).ExecuteDeleteAsync();
                await db.TripStudents.Where(record => record.TripId == id).ExecuteDeleteAsync();
                await db.Trips.Where(trip => trip.Id == id).ExecuteDeleteAsync();
            }
            foreach (var email in new[] { driverEmail, otherEmail, firstEmail, secondEmail, outsiderEmail })
            {
                var user = await session.Users.FindByEmailAsync(email);
                if (user is null) continue;
                await db.Drivers.Where(driver => driver.UserId == user.Id).ExecuteDeleteAsync();
                await db.Students.Where(student => student.UserId == user.Id).ExecuteDeleteAsync();
                Assert.True((await session.Users.DeleteAsync(user)).Succeeded);
            }
            await db.Buses.Where(record => record.Id == bus.Id).ExecuteDeleteAsync();
            await db.Routes.Where(record => record.Id == route.Id || record.Id == otherRoute.Id).ExecuteDeleteAsync();
        }

        Task<Student> StudentAsync(string email) =>
            db.Students.AsNoTracking().Include(record => record.User).SingleAsync(record => record.User.Email == email);
    }
}
