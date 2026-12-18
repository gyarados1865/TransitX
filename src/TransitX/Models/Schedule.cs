using System.ComponentModel.DataAnnotations;
namespace TransitX.Models;

public sealed class Schedule : IReviewed
{
    public int Id { get; set; }
    public int RouteId { get; set; }
    public TransportRoute Route { get; set; } = null!;
    public TimeOnly DepartureTime { get; set; }
    public TimeOnly ExpectedArrivalTime { get; set; }
    public OperatingDays OperatingDays { get; set; }
    public bool IsActive { get; set; } = true;
    public TripDirection Direction { get; set; } = TripDirection.ToCampus;

    // Records the office or seed data create are approved; driver submissions always set their status.
    public ApprovalStatus Approval { get; set; } = ApprovalStatus.Approved;
    [MaxLength(300)]
    public string? ReviewNote { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
}

/// <summary>Morning runs visit the stops in order and end at campus; return runs start at campus and run in reverse.</summary>
public enum TripDirection
{
    ToCampus = 0,
    FromCampus = 1
}

[Flags]
public enum OperatingDays
{
    None = 0,
    Monday = 1,
    Tuesday = 2,
    Wednesday = 4,
    Thursday = 8,
    Friday = 16,
    Saturday = 32,
    Sunday = 64
}
