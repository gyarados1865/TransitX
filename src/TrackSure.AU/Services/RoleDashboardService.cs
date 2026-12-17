using Microsoft.EntityFrameworkCore;
using TrackSure.AU.Authorization;
using TrackSure.AU.Data;
using TrackSure.AU.Models;

namespace TrackSure.AU.Services;

public sealed class RoleDashboardService(
    PortalAccess access, IDbContextFactory<ApplicationDbContext> contexts, TransportClock clock, AttendanceService attendance)
{
    public async Task<DriverDashboardData?> GetDriverAsync()
    {
        var user = await access.RequireRoleAsync(PortalRoles.Driver);
        await using var db = await contexts.CreateDbContextAsync();
        var driver = await db.Drivers.AsNoTracking().Where(driver => driver.UserId == user && driver.IsActive)
            .Select(driver => new { driver.Id, driver.User.FullName, driver.LicenseNumber }).SingleOrDefaultAsync();
        if (driver is null) return null;
        var trips = await GetTripsAsync(db.Trips.AsNoTracking().Where(trip => trip.DriverId == driver.Id));
        return new(driver.FullName, driver.LicenseNumber, trips);
    }

    public async Task<StudentDashboardData?> GetStudentAsync()
    {
        var user = await access.RequireRoleAsync(PortalRoles.Student);
        await using var db = await contexts.CreateDbContextAsync();
        var profile = await db.Students.AsNoTracking().Where(student => student.UserId == user)
            .Select(student => new StudentProfile(student.User.FullName, student.RegistrationNumber, student.User.Email!,
                student.User.PhoneNumber, student.Department, student.Semester, student.RouteId, student.Route.RouteName,
                student.Route.StartPoint, student.Route.EndPoint, student.Route.IsActive))
            .SingleOrDefaultAsync();
        if (profile is null) return null;

        var stops = await db.RouteStops.Where(stop => stop.RouteId == profile.RouteId).OrderBy(stop => stop.StopOrder)
            .Select(stop => new StudentStop(stop.StopOrder, stop.StopName, stop.LocationDescription)).ToListAsync();
        var schedules = await db.Schedules.Where(schedule => schedule.RouteId == profile.RouteId && schedule.IsActive && schedule.Route.IsActive)
            .OrderBy(schedule => schedule.DepartureTime)
            .Select(schedule => new StudentSchedule(schedule.DepartureTime, schedule.ExpectedArrivalTime, schedule.OperatingDays))
            .ToListAsync();
        var trips = await GetTripsAsync(db.Trips.AsNoTracking().Where(trip => trip.RouteId == profile.RouteId));
        var history = await attendance.GetStudentHistoryAsync(1);
        return new(profile, stops, schedules, trips, history);
    }

    private async Task<DashboardTrips> GetTripsAsync(IQueryable<Trip> trips)
    {
        var now = clock.Now.DateTime;
        var date = DateOnly.FromDateTime(now);
        var time = TimeOnly.FromDateTime(now);
        var current = await TripManagement.ProjectRows(trips.Where(trip => trip.Status == TripStatus.InProgress)
            .OrderByDescending(trip => trip.TripDate).ThenByDescending(trip => trip.StartTime).ThenByDescending(trip => trip.Id))
            .FirstOrDefaultAsync();
        var upcoming = await TripManagement.ProjectRows(trips.Where(trip => trip.Status == TripStatus.Scheduled &&
            (trip.TripDate > date || (trip.TripDate == date && trip.StartTime >= time)))
            .OrderBy(trip => trip.TripDate).ThenBy(trip => trip.StartTime).ThenBy(trip => trip.Id)).FirstOrDefaultAsync();
        var recent = await TripManagement.ProjectRows(trips.Where(trip =>
            (trip.Status == TripStatus.Completed || trip.Status == TripStatus.Cancelled) && trip.TripDate <= date)
            .OrderByDescending(trip => trip.TripDate).ThenByDescending(trip => trip.StartTime).ThenByDescending(trip => trip.Id))
            .FirstOrDefaultAsync();
        return new(current, upcoming, recent);
    }
}

public sealed record DashboardTrips(TripRow? Current, TripRow? Upcoming, TripRow? Recent);
public sealed record DriverDashboardData(string Name, string LicenseNumber, DashboardTrips Trips);
public sealed record StudentProfile(string Name, string Registration, string Email, string? Phone, string Department,
    int Semester, int RouteId, string Route, string Start, string End, bool ActiveRoute);
public sealed record StudentStop(int Order, string Name, string? Location);
public sealed record StudentSchedule(TimeOnly Departure, TimeOnly Arrival, OperatingDays Days);
public sealed record StudentDashboardData(StudentProfile Profile, IReadOnlyList<StudentStop> Stops,
    IReadOnlyList<StudentSchedule> Schedules, DashboardTrips Trips, StudentAttendanceReport Attendance);
