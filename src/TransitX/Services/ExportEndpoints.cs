using System.Text;
using TransitX.Authorization;

namespace TransitX.Services;

public static class ExportEndpoints
{
    public static void MapExportEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/admin/attendance/export", async (HttpContext context, AttendanceExport export, TransportClock clock,
            DateOnly? from, DateOnly? to) =>
        {
            var end = to ?? DateOnly.FromDateTime(clock.Now.DateTime);
            var start = from ?? end.AddDays(-29);
            if (start > end || end.DayNumber - start.DayNumber >= AttendanceExport.MaxDays)
            {
                return Results.BadRequest("Choose a start date on or before the end date, up to a year apart.");
            }

            return await FileAsync(context, () => export.ForAdminAsync(context.User, start, end, context.RequestAborted),
                $"transitx-attendance-{start:yyyy-MM-dd}-to-{end:yyyy-MM-dd}.csv");
        }).RequireAuthorization(policy => policy.RequireRole(PortalRoles.Admin));

        app.MapGet("/student/attendance/export", (HttpContext context, AttendanceExport export, TransportClock clock) =>
            FileAsync(context, () => export.ForStudentAsync(context.User, context.RequestAborted),
                $"my-attendance-{DateOnly.FromDateTime(clock.Now.DateTime):yyyy-MM-dd}.csv"))
            .RequireAuthorization(policy => policy.RequireRole(PortalRoles.Student));
    }

    private static async Task<IResult> FileAsync(HttpContext context, Func<Task<string>> build, string name)
    {
        string csv;
        try
        {
            csv = await build();
        }
        catch (UnauthorizedAccessException)
        {
            return Results.Forbid();
        }

        context.Response.Headers.CacheControl = "no-store";
        // A byte order mark lets spreadsheet programs read names in any script correctly.
        return Results.File([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(csv)], "text/csv; charset=utf-8", name);
    }
}
