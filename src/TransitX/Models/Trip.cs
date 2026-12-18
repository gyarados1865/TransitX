using System.ComponentModel.DataAnnotations;
namespace TransitX.Models;

public sealed class Trip : IReviewed
{
    public int Id { get; set; }
    public int BusId { get; set; }
    public Bus Bus { get; set; } = null!;
    public int DriverId { get; set; }
    public Driver Driver { get; set; } = null!;
    public int RouteId { get; set; }
    public TransportRoute Route { get; set; } = null!;
    public int? ScheduleId { get; set; }
    public Schedule? Schedule { get; set; }
    public DateOnly TripDate { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public TripStatus Status { get; set; } = TripStatus.Scheduled;

    // Records the office or seed data create are approved; driver submissions always set their status.
    public ApprovalStatus Approval { get; set; } = ApprovalStatus.Approved;
    [MaxLength(300)]
    public string? ReviewNote { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
}

public enum TripStatus
{
    Scheduled,
    InProgress,
    Completed,
    Cancelled
}
