using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;

namespace TransitX.Services;

/// <summary>
/// Announcements from the transport office. Administrators publish and remove them; students and drivers read the ones
/// addressed to everyone, to their role, or to their own route. Publishing also sends a notification to each recipient.
/// </summary>
public sealed class AnnouncementService(PortalAccess access, IDbContextFactory<ApplicationDbContext> contexts)
{
    public const int ListSize = 30;
    public const string Link = "/announcements";

    public async Task<IReadOnlyList<AnnouncementRow>> ListAsync(int take = ListSize)
    {
        var (userId, role) = await access.RequireAnyRoleAsync(PortalRoles.Admin, PortalRoles.Driver, PortalRoles.Student);
        await using var db = await contexts.CreateDbContextAsync();
        var visible = db.Announcements.AsNoTracking();
        if (role == PortalRoles.Student)
        {
            var routeId = await db.Students.Where(student => student.UserId == userId).Select(student => (int?)student.RouteId).SingleOrDefaultAsync();
            visible = visible.Where(item => item.Audience == AnnouncementAudience.Everyone || item.Audience == AnnouncementAudience.Students ||
                (item.Audience == AnnouncementAudience.Route && item.RouteId == routeId));
        }
        else if (role == PortalRoles.Driver)
        {
            var routeId = await db.Drivers.Where(driver => driver.UserId == userId).Select(driver => driver.RouteId).SingleOrDefaultAsync();
            visible = visible.Where(item => item.Audience == AnnouncementAudience.Everyone || item.Audience == AnnouncementAudience.Drivers ||
                (item.Audience == AnnouncementAudience.Route && item.RouteId != null && item.RouteId == routeId));
        }

        return await visible.OrderByDescending(item => item.CreatedAt).ThenByDescending(item => item.Id).Take(Math.Clamp(take, 1, ListSize))
            .Select(item => new AnnouncementRow(item.Id, item.Title, item.Body, item.Audience,
                item.Route == null ? null : item.Route.RouteName, item.CreatedAt, item.CreatedBy == null ? null : item.CreatedBy.FullName))
            .ToListAsync();
    }

    /// <summary>The newest announcement the member can see, if it is recent enough to feature on a dashboard.</summary>
    public async Task<AnnouncementRow?> LatestAsync(TimeSpan within)
    {
        var latest = (await ListAsync(1)).FirstOrDefault();
        return latest is not null && latest.CreatedAt >= DateTimeOffset.UtcNow - within ? latest : null;
    }

    public async Task<IReadOnlyList<AnnouncementRouteOption>> ListRoutesAsync()
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        return await db.Routes.AsNoTracking().Where(route => route.IsActive).OrderBy(route => route.RouteName)
            .Select(route => new AnnouncementRouteOption(route.Id, route.RouteName)).ToListAsync();
    }

    public async Task<PublishResult> PublishAsync(AnnouncementInput input)
    {
        var userId = await access.RequireRoleAsync(PortalRoles.Admin);
        var errors = InputValidation.GetErrors(input).ToList();
        if (!Enum.IsDefined(input.Audience)) errors.Add("Choose who should see the announcement.");
        if (input.Audience == AnnouncementAudience.Route && input.RouteId is null) errors.Add("Choose the route.");
        if (errors.Count > 0) return new(errors, 0);

        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        int? routeId = input.Audience == AnnouncementAudience.Route ? input.RouteId : null;
        if (routeId is int id && !await db.Routes.AnyAsync(route => route.Id == id && route.IsActive))
        {
            return new(["Choose an active route."], 0);
        }

        var title = input.Title.Trim();
        var body = input.Body.Trim();
        db.Announcements.Add(new Announcement { Title = title, Body = body, Audience = input.Audience, RouteId = routeId, CreatedById = userId });
        var recipients = await RecipientsAsync(db, input.Audience, routeId);
        await NotificationService.QueueAsync(db, recipients, NotificationKinds.Announcement, title, body, Link);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return new([], recipients.Count);
    }

    public async Task<bool> DeleteAsync(int id)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        return await db.Announcements.Where(item => item.Id == id).ExecuteDeleteAsync() > 0;
    }

    public static string Describe(AnnouncementAudience audience, string? route) => audience switch
    {
        AnnouncementAudience.Students => "All students",
        AnnouncementAudience.Drivers => "All drivers",
        AnnouncementAudience.Route => $"{route ?? "One route"} riders and driver",
        _ => "Everyone"
    };

    /// <summary>Active members the announcement reaches.</summary>
    private static async Task<List<string>> RecipientsAsync(ApplicationDbContext db, AnnouncementAudience audience, int? routeId)
    {
        var students = db.Students.Where(student => student.User.IsActive);
        var drivers = db.Drivers.Where(driver => driver.IsActive && driver.User.IsActive);
        if (audience == AnnouncementAudience.Route)
        {
            students = students.Where(student => student.RouteId == routeId);
            drivers = drivers.Where(driver => driver.RouteId == routeId);
        }

        var ids = new List<string>();
        if (audience != AnnouncementAudience.Drivers) ids.AddRange(await students.Select(student => student.UserId).ToListAsync());
        if (audience != AnnouncementAudience.Students) ids.AddRange(await drivers.Select(driver => driver.UserId).ToListAsync());
        return [.. ids.Distinct()];
    }
}

public sealed class AnnouncementInput
{
    [Required(ErrorMessage = "Enter a title."), StringLength(120, ErrorMessage = "Keep the title under 120 characters.")]
    public string Title { get; set; } = "";

    [Required(ErrorMessage = "Enter the message."), StringLength(1000, ErrorMessage = "Keep the message under 1,000 characters.")]
    public string Body { get; set; } = "";

    public AnnouncementAudience Audience { get; set; } = AnnouncementAudience.Everyone;
    public int? RouteId { get; set; }
}

public sealed record AnnouncementRow(int Id, string Title, string Body, AnnouncementAudience Audience, string? Route,
    DateTimeOffset CreatedAt, string? Author)
{
    public string AudienceLabel => AnnouncementService.Describe(Audience, Route);
}

public sealed record AnnouncementRouteOption(int Id, string Name);
public sealed record PublishResult(IReadOnlyList<string> Errors, int Recipients);
