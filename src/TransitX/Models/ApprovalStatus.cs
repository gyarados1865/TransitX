namespace TransitX.Models;

/// <summary>
/// Where a driver's route, schedule or trip stands with the transport office. Only approved records are in service.
/// Draft is for a route the driver is still planning; schedules and trips go straight to Pending.
/// </summary>
public enum ApprovalStatus
{
    Pending,
    Approved,
    Rejected,
    Draft
}

/// <summary>The review fields shared by records a driver submits and an administrator approves.</summary>
public interface IReviewed
{
    ApprovalStatus Approval { get; set; }
    string? ReviewNote { get; set; }
    DateTimeOffset? SubmittedAt { get; set; }
    DateTimeOffset? ReviewedAt { get; set; }
}
