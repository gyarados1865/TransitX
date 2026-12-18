using Microsoft.EntityFrameworkCore;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;

namespace TransitX.Services;

/// <summary>
/// Boarding lists and Present/Absent marks. Only the trip's own driver records attendance; the transport office views and
/// exports it.
/// </summary>
public sealed class AttendanceService(PortalAccess access, IDbContextFactory<ApplicationDbContext> contexts)
{
    public async Task<AttendanceSheet?> GetSheetAsync(int tripId, bool administrative)
    {
        var user = await access.RequireRoleAsync(administrative ? PortalRoles.Admin : PortalRoles.Driver);
        await using var db = await contexts.CreateDbContextAsync();
        var trip = await FindTripAsync(db, tripId, user, administrative);
        if (trip is null) return null;

        var students = trip.Status == TripStatus.Scheduled
            ? db.Students.Where(student => student.RouteId == trip.RouteId && student.User.IsActive)
            : db.TripStudents.Where(entry => entry.TripId == tripId).Select(entry => entry.Student);
        var roster = await students.OrderBy(student => student.User.FullName).ThenBy(student => student.Id)
            .Select(student => new { student.Id, student.RegistrationNumber, student.User.FullName }).ToListAsync();
        var records = await db.Attendance.Where(record => record.TripId == tripId)
            .ToDictionaryAsync(record => record.StudentId, record => record.Status);
        return new(trip.Id, trip.Route, trip.Date, trip.Status,
            roster.Select(student => new BoardingStudent(student.Id, student.FullName, student.RegistrationNumber,
                records.GetValueOrDefault(student.Id))).ToArray()) { Recording = !administrative };
    }

    public async Task<IReadOnlyList<string>> SaveAsync(int tripId, IReadOnlyList<AttendanceMark> marks)
    {
        var user = await access.RequireRoleAsync(PortalRoles.Driver);
        if (marks.Count == 0 || marks.Select(mark => mark.StudentId).Distinct().Count() != marks.Count ||
            marks.Any(mark => mark.Status is not (AttendanceStatus.Present or AttendanceStatus.Absent)))
        {
            return ["Choose Present or Absent once for each student."];
        }

        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await TransportLocks.TripAsync(db, tripId);
        var trip = await FindTripAsync(db, tripId, user, administrative: false);
        if (trip is null || trip.Status is not (TripStatus.InProgress or TripStatus.Completed))
        {
            return ["Attendance cannot be recorded for this trip."];
        }

        var roster = (await db.TripStudents.Where(entry => entry.TripId == tripId)
            .Select(entry => entry.StudentId).ToListAsync()).ToHashSet();
        if (marks.Count != roster.Count || marks.Any(mark => !roster.Contains(mark.StudentId)))
        {
            return ["Mark every student on the trip's boarding list."];
        }

        var records = await db.Attendance.Where(record => record.TripId == tripId).ToDictionaryAsync(record => record.StudentId);
        foreach (var mark in marks)
        {
            var current = records.GetValueOrDefault(mark.StudentId)?.Status ?? AttendanceStatus.Unmarked;
            if (current != mark.OriginalStatus && current != mark.Status)
            {
                return ["Attendance changed in another session. Reload the boarding list and review the current marks."];
            }
        }

        var changed = new Dictionary<int, AttendanceStatus>();
        foreach (var mark in marks)
        {
            var record = records.GetValueOrDefault(mark.StudentId);
            if (record?.Status == mark.Status) continue;
            changed[mark.StudentId] = mark.Status;
            if (record is null)
            {
                record = new Attendance
                {
                    TripId = tripId, StudentId = mark.StudentId, AttendanceDate = trip.Date, MarkedByUserId = user
                };
                db.Attendance.Add(record);
            }

            record.Status = mark.Status;
            record.MarkedByUserId = user;
            record.MarkedByDriverId = trip.DriverId;
        }

        var studentUsers = await db.Students.Where(student => changed.Keys.Contains(student.Id))
            .Select(student => new { student.Id, student.UserId }).ToListAsync();
        foreach (var student in studentUsers)
        {
            var status = changed[student.Id];
            await NotificationService.QueueAsync(db, [student.UserId], NotificationKinds.Attendance, $"Marked {status}",
                $"You were marked {status.ToString().ToLowerInvariant()} on the {trip.Route} trip on {trip.Date:ddd d MMM}.", "/student/attendance");
        }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return [];
    }

    public async Task<StudentAttendanceReport> GetStudentHistoryAsync(int page)
    {
        var user = await access.RequireRoleAsync(PortalRoles.Student);
        await using var db = await contexts.CreateDbContextAsync();
        var records = db.Attendance.AsNoTracking().Where(record => record.Student.UserId == user);
        var counts = await records.GroupBy(record => record.Status)
            .Select(group => new { group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.Key, group => group.Count);
        var history = await records.OrderByDescending(record => record.AttendanceDate).ThenByDescending(record => record.Id)
            .Select(record => new AttendanceHistoryRow(record.AttendanceDate, record.Trip.Route.RouteName,
                record.Trip.StartTime, record.Status)).GetPageAsync(page);
        return new(counts.GetValueOrDefault(AttendanceStatus.Present), counts.GetValueOrDefault(AttendanceStatus.Absent), history);
    }

    private static Task<AttendanceTrip?> FindTripAsync(ApplicationDbContext db, int id, string user, bool administrative) =>
        db.Trips.AsNoTracking().Where(trip => trip.Id == id && trip.Approval == ApprovalStatus.Approved &&
                (administrative || (trip.Driver.UserId == user && trip.Driver.IsActive)))
            .Select(trip => new AttendanceTrip(trip.Id, trip.RouteId, trip.Route.RouteName,
                trip.DriverId, trip.TripDate, trip.Status)).SingleOrDefaultAsync();

    private sealed record AttendanceTrip(int Id, int RouteId, string Route, int DriverId, DateOnly Date, TripStatus Status);
}

public sealed record BoardingStudent(int Id, string Name, string Registration, AttendanceStatus Status);
public sealed record AttendanceSheet(int TripId, string Route, DateOnly Date, TripStatus Status, IReadOnlyList<BoardingStudent> Students)
{
    /// <summary>True for the trip's driver, who records the marks; false for the transport office, which only views them.</summary>
    public bool Recording { get; init; }
    public bool CanEdit => Recording && Status is (TripStatus.InProgress or TripStatus.Completed);
}

public sealed record AttendanceMark(int StudentId, AttendanceStatus OriginalStatus, AttendanceStatus Status);
public sealed record AttendanceHistoryRow(DateOnly Date, string Route, TimeOnly Departure, AttendanceStatus Status);
public sealed record StudentAttendanceReport(int Present, int Absent, TablePage<AttendanceHistoryRow> History)
{
    public decimal? Rate => Present + Absent == 0 ? null : (decimal)Present / (Present + Absent);
}
