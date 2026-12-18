using Microsoft.EntityFrameworkCore;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;

namespace TransitX.Services;

public sealed class AdminDashboardService(PortalAccess access, IDbContextFactory<ApplicationDbContext> contexts)
{
    public async Task<AdminDashboardData> GetAsync(CancellationToken cancellationToken = default)
    {
        await access.RequireRoleAsync(PortalRoles.Admin, cancellationToken);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        var students = await db.Students.CountAsync(student => student.User.IsActive, cancellationToken);
        var drivers = await db.Drivers.CountAsync(driver => driver.IsActive && driver.User.IsActive, cancellationToken);
        var buses = await db.Buses.CountAsync(cancellationToken);
        var routes = await db.Routes.CountAsync(route => route.IsActive, cancellationToken);
        var tripTotals = await db.Trips.Where(trip => trip.Approval == ApprovalStatus.Approved).GroupBy(trip => trip.Status)
            .Select(group => new { group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.Key, group => group.Count, cancellationToken);
        var attendanceTotals = await db.Attendance.GroupBy(record => record.Status)
            .Select(group => new { group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.Key, group => group.Count, cancellationToken);

        var trips = await db.Trips.AsNoTracking().Where(trip => trip.Approval == ApprovalStatus.Approved)
            .OrderByDescending(trip => trip.TripDate).ThenByDescending(trip => trip.StartTime).ThenByDescending(trip => trip.Id)
            .Take(6)
            .Select(trip => new DashboardTrip(trip.Route.RouteName, trip.Bus.RegistrationNumber,
                trip.Driver.User.FullName, trip.TripDate, trip.StartTime, trip.Status))
            .ToListAsync(cancellationToken);

        var attendance = await db.Attendance.AsNoTracking()
            .OrderByDescending(record => record.CreatedAt).ThenByDescending(record => record.Id)
            .Take(6)
            .Select(record => new DashboardAttendance(record.Student.User.FullName, record.Trip.Route.RouteName,
                record.AttendanceDate, record.Status))
            .ToListAsync(cancellationToken);

        return new(students, drivers, buses, routes, tripTotals.GetValueOrDefault(TripStatus.Scheduled),
            tripTotals.GetValueOrDefault(TripStatus.InProgress), tripTotals.GetValueOrDefault(TripStatus.Completed),
            attendanceTotals.GetValueOrDefault(AttendanceStatus.Present), attendanceTotals.GetValueOrDefault(AttendanceStatus.Absent), trips, attendance,
            await ReviewQueue.CountAsync(db));
    }
}

public sealed record AdminDashboardData(
    int Students, int Drivers, int Buses, int Routes, int Scheduled, int InProgress, int Completed,
    int Present, int Absent, IReadOnlyList<DashboardTrip> Trips, IReadOnlyList<DashboardAttendance> Attendance, ReviewCounts Reviews);

public sealed record DashboardTrip(string Route, string Bus, string Driver, DateOnly Date, TimeOnly Time, TripStatus Status);

public sealed record DashboardAttendance(string Student, string Route, DateOnly Date, AttendanceStatus Status);
