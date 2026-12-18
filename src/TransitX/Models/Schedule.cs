namespace TransitX.Models;

public sealed class Schedule
{
    public int Id { get; set; }
    public int RouteId { get; set; }
    public TransportRoute Route { get; set; } = null!;
    public TimeOnly DepartureTime { get; set; }
    public TimeOnly ExpectedArrivalTime { get; set; }
    public OperatingDays OperatingDays { get; set; }
    public bool IsActive { get; set; } = true;
    public TripDirection Direction { get; set; } = TripDirection.ToCampus;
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
