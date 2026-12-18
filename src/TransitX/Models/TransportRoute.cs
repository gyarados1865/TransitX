using System.ComponentModel.DataAnnotations;

namespace TransitX.Models;

public sealed class TransportRoute : IReviewed
{
    public int Id { get; set; }

    [MaxLength(100)]
    public required string RouteName { get; set; }

    [MaxLength(120)]
    public required string StartPoint { get; set; }

    [MaxLength(120)]
    public required string EndPoint { get; set; }

    [MaxLength(400)]
    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;

    // Records the office or seed data create are approved; driver submissions always set their status.
    public ApprovalStatus Approval { get; set; } = ApprovalStatus.Approved;
    [MaxLength(300)]
    public string? ReviewNote { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public ICollection<RouteStop> Stops { get; } = new List<RouteStop>();

    // Cached road plan for the morning direction: stop 1, stop 2, ... then campus.
    /// <summary>GeoJSON-style [longitude, latitude] pairs of the line to draw.</summary>
    public string? PathJson { get; set; }

    /// <summary>Seconds for each leg: stop 1 to stop 2, and so on, ending with the last stop to campus.</summary>
    public int[]? LegSeconds { get; set; }

    public int[]? LegMeters { get; set; }

    /// <summary>"road" when the road service planned the route, "estimate" when it was worked out from distance.</summary>
    [MaxLength(10)]
    public string? TimingSource { get; set; }

    public DateTimeOffset? TimingUpdatedAt { get; set; }
}
