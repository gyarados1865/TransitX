using System.ComponentModel.DataAnnotations;

namespace TransitX.Models;

public sealed class Notification
{
    public long Id { get; set; }
    public required string UserId { get; set; }

    [MaxLength(20)]
    public required string Kind { get; set; }

    [MaxLength(120)]
    public required string Title { get; set; }

    [MaxLength(400)]
    public required string Body { get; set; }

    /// <summary>A local path inside the portal, such as /student/attendance.</summary>
    [MaxLength(200)]
    public string? Link { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
}

public static class NotificationKinds
{
    public const string Account = "account";
    public const string Trip = "trip";
    public const string Attendance = "attendance";
    public const string Route = "route";
    public const string Announcement = "announcement";
    public const string Security = "security";

    public static readonly string[] All = [Account, Trip, Attendance, Route, Announcement, Security];

    /// <summary>The Settings switch that silences a kind, or None when the kind cannot be muted.</summary>
    public static NotificationMute MuteFor(string kind) => kind switch
    {
        Trip => NotificationMute.Trip,
        Attendance => NotificationMute.Attendance,
        Route => NotificationMute.Route,
        Announcement => NotificationMute.Announcement,
        _ => NotificationMute.None
    };
}
