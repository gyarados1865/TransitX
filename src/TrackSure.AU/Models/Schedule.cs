namespace TrackSure.AU.Models;

public sealed class Schedule
{
    public int Id { get; set; }
    public int RouteId { get; set; }
    public TransportRoute Route { get; set; } = null!;
    public TimeOnly DepartureTime { get; set; }
    public TimeOnly ExpectedArrivalTime { get; set; }
    public OperatingDays OperatingDays { get; set; }
    public bool IsActive { get; set; } = true;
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
