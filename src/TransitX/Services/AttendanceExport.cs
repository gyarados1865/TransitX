using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;

namespace TransitX.Services;

/// <summary>Attendance as CSV: the register for administrators over a date range, or a student's own history.</summary>
public sealed class AttendanceExport(PortalAccess access, IDbContextFactory<ApplicationDbContext> contexts)
{
    public const int MaxDays = 366;
    public const int MaxRows = 50_000;

    public async Task<string> ForAdminAsync(ClaimsPrincipal principal, DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        await access.RequireRoleAsync(principal, PortalRoles.Admin, cancellationToken);
        if (to < from || to.DayNumber - from.DayNumber >= MaxDays) throw new ArgumentOutOfRangeException(nameof(to), "Choose a range of up to a year.");
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await db.Attendance.AsNoTracking().Where(mark => mark.AttendanceDate >= from && mark.AttendanceDate <= to)
            .OrderBy(mark => mark.AttendanceDate).ThenBy(mark => mark.Trip.StartTime).ThenBy(mark => mark.Trip.Route.RouteName)
            .ThenBy(mark => mark.Student.User.FullName).ThenBy(mark => mark.Id)
            .Take(MaxRows)
            .Select(mark => new
            {
                mark.AttendanceDate, mark.Trip.StartTime, Route = mark.Trip.Route.RouteName, Bus = mark.Trip.Bus.RegistrationNumber,
                Driver = mark.Trip.Driver.User.FullName, Student = mark.Student.User.FullName, mark.Student.RegistrationNumber,
                mark.Student.Department, mark.Status, MarkedBy = mark.MarkedByUser.FullName, mark.CreatedAt
            })
            .ToListAsync(cancellationToken);
        return Csv.Write(
            ["Date", "Departure", "Route", "Bus", "Driver", "Student", "Registration number", "Department", "Status", "Marked by", "Marked at (UTC)"],
            rows.Select(row => new[]
            {
                Date(row.AttendanceDate), Time(row.StartTime), row.Route, row.Bus, row.Driver, row.Student, row.RegistrationNumber,
                row.Department, row.Status.ToString(), row.MarkedBy, row.CreatedAt.UtcDateTime.ToString("yyyy-MM-dd h:mm tt", CultureInfo.InvariantCulture)
            }));
    }

    public async Task<string> ForStudentAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
    {
        var userId = await access.RequireRoleAsync(principal, PortalRoles.Student, cancellationToken);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await db.Attendance.AsNoTracking().Where(mark => mark.Student.UserId == userId)
            .OrderByDescending(mark => mark.AttendanceDate).ThenByDescending(mark => mark.Id).Take(MaxRows)
            .Select(mark => new { mark.AttendanceDate, mark.Trip.StartTime, mark.Trip.EndTime, Route = mark.Trip.Route.RouteName,
                Bus = mark.Trip.Bus.RegistrationNumber, mark.Status })
            .ToListAsync(cancellationToken);
        return Csv.Write(["Date", "Departure", "Arrival", "Route", "Bus", "Status"],
            rows.Select(row => new[] { Date(row.AttendanceDate), Time(row.StartTime), Time(row.EndTime), row.Route, row.Bus, row.Status.ToString() }));
    }

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Time(TimeOnly time) => time.ToString("h:mm tt", CultureInfo.InvariantCulture);
}

/// <summary>RFC 4180 CSV with protection against spreadsheet formula injection.</summary>
public static class Csv
{
    public static string Write(IReadOnlyList<string> header, IEnumerable<IReadOnlyList<string?>> rows)
    {
        var text = new StringBuilder();
        Line(text, header);
        foreach (var row in rows) Line(text, row);
        return text.ToString();
    }

    /// <summary>
    /// Quotes a value when needed. A value a spreadsheet would read as a formula gets a leading apostrophe, so a name such as
    /// "=HYPERLINK(...)" stays text.
    /// </summary>
    public static string Cell(string? value)
    {
        value ??= "";
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r') value = "'" + value;
        return value.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }

    private static void Line(StringBuilder text, IEnumerable<string?> cells)
    {
        text.AppendJoin(',', cells.Select(Cell));
        text.Append("\r\n");
    }
}
