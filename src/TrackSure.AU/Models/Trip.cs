namespace TrackSure.AU.Models;

public sealed class Trip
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
}

public enum TripStatus
{
    Scheduled,
    InProgress,
    Completed,
    Cancelled
}
