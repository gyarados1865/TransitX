using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;

namespace TransitX.Models;

public sealed class ApplicationUser : IdentityUser
{
    [MaxLength(120)]
    public required string FullName { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Notification kinds the member turned off in Settings. Account and security notices always arrive.</summary>
    public NotificationMute MutedNotifications { get; set; }
}

[Flags]
public enum NotificationMute
{
    None = 0,
    Trip = 1,
    Attendance = 2,
    Route = 4,
    Announcement = 8
}
