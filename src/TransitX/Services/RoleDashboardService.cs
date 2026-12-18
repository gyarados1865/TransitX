using Microsoft.EntityFrameworkCore;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;

namespace TransitX.Services;

public sealed class RoleDashboardService(
    PortalAccess access, IDbContextFactory<ApplicationDbContext> contexts, TransportClock clock, AttendanceService attendance)
{
    public async Task<DriverDashboardData?> GetDriverAsync()
    {
        var user = await access.RequireRoleAsync(PortalRoles.Driver);
        await using var db = await contexts.CreateDbContextAsync();
        var driver = await db.Drivers.AsNoTracking().Where(driver => driver.UserId == user && driver.IsActive)
            .Select(driver => new
            {
                driver.Id, driver.User.FullName, driver.LicenseNumber,
                Bus = driver.Bus == null ? null : driver.Bus.RegistrationNumber,
                Route = driver.Route == null ? null : driver.Route.RouteName,
                RouteApproval = driver.Route == null ? (ApprovalStatus?)null : driver.Route.Approval
            }).SingleOrDefaultAsync();
        if (driver is null) return null;
        var trips = await GetTripsAsync(db.Trips.AsNoTracking().Where(trip => trip.DriverId == driver.Id && trip.Approval == ApprovalStatus.Approved));
        return new(driver.FullName, driver.LicenseNumber, trips) { Bus = driver.Bus, Route = driver.Route, RouteApproval = driver.RouteApproval };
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
        var trips = await GetTripsAsync(db.Trips.AsNoTracking().Where(trip => trip.RouteId == profile.RouteId && trip.Approval == ApprovalStatus.Approved));
        var history = await attendance.GetStudentHistoryAsync(1);
        return new(profile, stops, schedules, trips, history);
    }

    /// <summary>Upcoming runs on the student's route and their recent results, with the student's own attendance mark.</summary>
    public async Task<StudentTripsData?> GetStudentTripsAsync()
    {
        var user = await access.RequireRoleAsync(PortalRoles.Student);
        await using var db = await contexts.CreateDbContextAsync();
        var student = await db.Students.AsNoTracking().Where(student => student.UserId == user)
            .Select(student => new { student.Id, student.RouteId, student.Route.RouteName }).SingleOrDefaultAsync();
        if (student is null) return null;

        var today = DateOnly.FromDateTime(clock.Now.DateTime);
        var since = today.AddDays(-30);
        var routeTrips = db.Trips.AsNoTracking().Where(trip => trip.RouteId == student.RouteId && trip.Approval == ApprovalStatus.Approved);
        var upcoming = await TripManagement.ProjectRows(routeTrips
                .Where(trip => trip.Status == TripStatus.InProgress || (trip.Status == TripStatus.Scheduled && trip.TripDate >= today))
                .OrderBy(trip => trip.TripDate).ThenBy(trip => trip.StartTime).ThenBy(trip => trip.Id))
            .Take(20).ToListAsync();
        var recent = await TripManagement.ProjectRows(routeTrips
                .Where(trip => (trip.Status == TripStatus.Completed || trip.Status == TripStatus.Cancelled) && trip.TripDate >= since)
                .OrderByDescending(trip => trip.TripDate).ThenByDescending(trip => trip.StartTime).ThenByDescending(trip => trip.Id))
            .Take(20).ToListAsync();
        var tripIds = recent.Select(trip => trip.Id).ToList();
        var marks = await db.Attendance.AsNoTracking().Where(mark => mark.StudentId == student.Id && tripIds.Contains(mark.TripId))
            .ToDictionaryAsync(mark => mark.TripId, mark => mark.Status);
        return new(student.RouteName, upcoming,
            [.. recent.Select(trip => new StudentTripResult(trip, marks.GetValueOrDefault(trip.Id, AttendanceStatus.Unmarked)))]);
    }

    /// <summary>
    /// Students riding the driver's assigned route, with the stop each boards at. Home locations and contact details stay private.
    /// </summary>
    public async Task<DriverRidersData?> GetDriverRidersAsync()
    {
        var user = await access.RequireRoleAsync(PortalRoles.Driver);
        await using var db = await contexts.CreateDbContextAsync();
        var driver = await db.Drivers.AsNoTracking().Where(driver => driver.UserId == user && driver.IsActive)
            .Select(driver => new { driver.RouteId }).SingleOrDefaultAsync();
        if (driver is null) return null;
        if (driver.RouteId is not int routeId) return new(null, []);
        var riders = await db.Students.AsNoTracking().Where(student => student.RouteId == routeId && student.User.IsActive)
            .OrderBy(student => student.User.FullName).ThenBy(student => student.Id)
            .Select(student => new RiderRow(student.User.FullName, student.RegistrationNumber, student.Department, student.Semester, student.StopId))
            .ToListAsync();
        return new(routeId, riders);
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
            trip.Status == TripStatus.Completed || trip.Status == TripStatus.Cancelled)
            .OrderByDescending(trip => trip.TripDate).ThenByDescending(trip => trip.StartTime).ThenByDescending(trip => trip.Id))
            .FirstOrDefaultAsync();
        return new(current, upcoming, recent);
    }
}

public sealed record DashboardTrips(TripRow? Current, TripRow? Upcoming, TripRow? Recent);
public sealed record DriverDashboardData(string Name, string LicenseNumber, DashboardTrips Trips)
{
    public string? Bus { get; init; }
    public string? Route { get; init; }
    public ApprovalStatus? RouteApproval { get; init; }
}
public sealed record StudentProfile(string Name, string Registration, string Email, string? Phone, string Department,
    int Semester, int RouteId, string Route, string Start, string End, bool ActiveRoute);
public sealed record StudentStop(int Order, string Name, string? Location);
public sealed record StudentSchedule(TimeOnly Departure, TimeOnly Arrival, OperatingDays Days);
public sealed record StudentTripsData(string Route, IReadOnlyList<TripRow> Upcoming, IReadOnlyList<StudentTripResult> Recent);
public sealed record StudentTripResult(TripRow Trip, AttendanceStatus Mark);
public sealed record RiderRow(string Name, string Registration, string Department, int Semester, int? StopId);
public sealed record DriverRidersData(int? RouteId, IReadOnlyList<RiderRow> Riders);
public sealed record StudentDashboardData(StudentProfile Profile, IReadOnlyList<StudentStop> Stops,
    IReadOnlyList<StudentSchedule> Schedules, DashboardTrips Trips, StudentAttendanceReport Attendance);
