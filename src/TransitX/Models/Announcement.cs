using System.ComponentModel.DataAnnotations;

namespace TransitX.Models;

/// <summary>A message from the transport office to everyone, one role, or the riders and driver of one route.</summary>
public sealed class Announcement
{
    public int Id { get; set; }

    [MaxLength(120)]
    public required string Title { get; set; }

    [MaxLength(1000)]
    public required string Body { get; set; }

    public AnnouncementAudience Audience { get; set; }

    /// <summary>Set only when the audience is one route.</summary>
    public int? RouteId { get; set; }
    public TransportRoute? Route { get; set; }

    /// <summary>The administrator who published it; cleared if their account is removed.</summary>
    [MaxLength(450)]
    public string? CreatedById { get; set; }
    public ApplicationUser? CreatedBy { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum AnnouncementAudience
{
    Everyone,
    Students,
    Drivers,
    Route
}
