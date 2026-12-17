namespace TrackSure.AU.Models;

public sealed class Attendance
{
    public int Id { get; set; }
    public int StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public int TripId { get; set; }
    public Trip Trip { get; set; } = null!;
    public DateOnly AttendanceDate { get; set; }
    public AttendanceStatus Status { get; set; }
    public int? MarkedByDriverId { get; set; }
    public Driver? MarkedByDriver { get; set; }
    public required string MarkedByUserId { get; set; }
    public ApplicationUser MarkedByUser { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum AttendanceStatus
{
    Unmarked,
    Present,
    Absent
}
