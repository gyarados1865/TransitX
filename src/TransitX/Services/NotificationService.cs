using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;

namespace TransitX.Services;

/// <summary>
/// Reads and updates the signed-in member's notifications. The static Queue methods add notifications to
/// a caller's context so they commit, or roll back, together with the change they describe.
/// </summary>
public sealed class NotificationService(IDbContextFactory<ApplicationDbContext> contexts, IOptions<IdentityOptions> options)
{
    public const int MenuSize = 5;

    /// <summary>Adds a notification for each recipient who has not muted this kind. The caller saves the context.</summary>
    public static async Task QueueAsync(ApplicationDbContext db, IEnumerable<string> userIds, string kind, string title, string body, string? link)
    {
        var recipients = userIds.Distinct().ToArray();
        if (recipients.Length == 0) return;
        var mute = NotificationKinds.MuteFor(kind);
        if (mute != NotificationMute.None)
        {
            recipients = await db.Users.Where(user => recipients.Contains(user.Id) && (user.MutedNotifications & mute) == 0)
                .Select(user => user.Id).ToArrayAsync();
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var userId in recipients)
        {
            db.Notifications.Add(new Notification
            {
                UserId = userId,
                Kind = kind,
                Title = Trim(title, 120),
                Body = Trim(body, 400),
                Link = link,
                CreatedAt = now
            });
        }
    }

    public static async Task QueueForRoleAsync(ApplicationDbContext db, string role, string kind, string title, string body, string? link)
    {
        var recipients = await (from userRole in db.UserRoles
                                join identityRole in db.Roles on userRole.RoleId equals identityRole.Id
                                join user in db.Users on userRole.UserId equals user.Id
                                where identityRole.Name == role && user.IsActive
                                select user.Id).ToListAsync();
        await QueueAsync(db, recipients, kind, title, body, link);
    }

    public static async Task QueueForRouteStudentsAsync(ApplicationDbContext db, int routeId, string kind, string title, string body, string? link)
    {
        var recipients = await db.Students.Where(student => student.RouteId == routeId && student.User.IsActive)
            .Select(student => student.UserId).ToListAsync();
        await QueueAsync(db, recipients, kind, title, body, link);
    }

    public async Task<NotificationMute> GetMutedAsync(ClaimsPrincipal principal)
    {
        await using var db = await contexts.CreateDbContextAsync();
        var userId = await ResolveAsync(db, principal) ?? throw new UnauthorizedAccessException();
        return await db.Users.Where(user => user.Id == userId).Select(user => user.MutedNotifications).SingleAsync();
    }

    public async Task SetMutedAsync(ClaimsPrincipal principal, NotificationMute muted)
    {
        const NotificationMute allowed = NotificationMute.Trip | NotificationMute.Attendance | NotificationMute.Route | NotificationMute.Announcement;
        await using var db = await contexts.CreateDbContextAsync();
        var userId = await ResolveAsync(db, principal) ?? throw new UnauthorizedAccessException();
        await db.Users.Where(user => user.Id == userId)
            .ExecuteUpdateAsync(update => update.SetProperty(user => user.MutedNotifications, muted & allowed));
    }

    public async Task<NotificationSummary> GetSummaryAsync(ClaimsPrincipal principal)
    {
        await using var db = await contexts.CreateDbContextAsync();
        var userId = await ResolveAsync(db, principal);
        if (userId is null) return new(0, []);
        var mine = db.Notifications.AsNoTracking().Where(row => row.UserId == userId);
        var unread = await mine.CountAsync(row => row.ReadAt == null);
        var latest = await Project(mine.OrderByDescending(row => row.CreatedAt).ThenByDescending(row => row.Id).Take(MenuSize))
            .ToListAsync();
        return new(unread, latest);
    }

    public async Task<TablePage<NotificationItem>> ListAsync(ClaimsPrincipal principal, bool unreadOnly, int page)
    {
        await using var db = await contexts.CreateDbContextAsync();
        var userId = await ResolveAsync(db, principal) ?? throw new UnauthorizedAccessException();
        var mine = db.Notifications.AsNoTracking().Where(row => row.UserId == userId);
        if (unreadOnly) mine = mine.Where(row => row.ReadAt == null);
        return await Project(mine.OrderByDescending(row => row.CreatedAt).ThenByDescending(row => row.Id)).GetPageAsync(page);
    }

    /// <summary>Marks one of the caller's notifications read and returns where it points, or null if it is not theirs.</summary>
    public async Task<string?> OpenAsync(ClaimsPrincipal principal, long id)
    {
        await using var db = await contexts.CreateDbContextAsync();
        var userId = await ResolveAsync(db, principal) ?? throw new UnauthorizedAccessException();
        var notification = await db.Notifications.SingleOrDefaultAsync(row => row.Id == id && row.UserId == userId);
        if (notification is null) return null;
        notification.ReadAt ??= DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        return notification.Link ?? "/notifications";
    }

    public async Task<int> MarkAllReadAsync(ClaimsPrincipal principal)
    {
        await using var db = await contexts.CreateDbContextAsync();
        var userId = await ResolveAsync(db, principal) ?? throw new UnauthorizedAccessException();
        var now = DateTimeOffset.UtcNow;
        return await db.Notifications.Where(row => row.UserId == userId && row.ReadAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.ReadAt, now));
    }

    public async Task<int> ClearReadAsync(ClaimsPrincipal principal)
    {
        await using var db = await contexts.CreateDbContextAsync();
        var userId = await ResolveAsync(db, principal) ?? throw new UnauthorizedAccessException();
        return await db.Notifications.Where(row => row.UserId == userId && row.ReadAt != null).ExecuteDeleteAsync();
    }

    private async Task<string?> ResolveAsync(ApplicationDbContext db, ClaimsPrincipal principal)
    {
        var claims = options.Value.ClaimsIdentity;
        var userId = principal.FindFirstValue(claims.UserIdClaimType);
        var stamp = principal.FindFirstValue(claims.SecurityStampClaimType);
        if (userId is null || stamp is null) return null;
        var valid = await db.Users.AnyAsync(user => user.Id == userId && user.SecurityStamp == stamp && user.IsActive);
        return valid ? userId : null;
    }

    private static IQueryable<NotificationItem> Project(IQueryable<Notification> rows) =>
        rows.Select(row => new NotificationItem(row.Id, row.Kind, row.Title, row.Body, row.Link, row.CreatedAt, row.ReadAt != null));

    private static string Trim(string text, int length) => text.Length <= length ? text : text[..(length - 1)] + "…";

    public static string IconFor(string kind) => kind switch
    {
        NotificationKinds.Trip => "bus",
        NotificationKinds.Attendance => "attendance",
        NotificationKinds.Route => "route",
        NotificationKinds.Announcement => "megaphone",
        NotificationKinds.Security => "shield",
        _ => "user"
    };

    public static string Ago(DateTimeOffset when, DateTimeOffset now)
    {
        var span = now - when;
        if (span < TimeSpan.FromMinutes(1)) return "Just now";
        if (span < TimeSpan.FromHours(1)) return $"{(int)span.TotalMinutes} min ago";
        if (span < TimeSpan.FromDays(1)) return $"{(int)span.TotalHours} h ago";
        if (span < TimeSpan.FromDays(2)) return "Yesterday";
        return span < TimeSpan.FromDays(7) ? $"{(int)span.TotalDays} days ago" : when.ToOffset(now.Offset).ToString("d MMM yyyy");
    }
}

public sealed record NotificationItem(long Id, string Kind, string Title, string Body, string? Link, DateTimeOffset CreatedAt, bool IsRead);

public sealed record NotificationSummary(int Unread, IReadOnlyList<NotificationItem> Latest);
