using System.ComponentModel.DataAnnotations;

namespace TrackSure.AU.Models;

public sealed class Bus
{
    public int Id { get; set; }

    [MaxLength(40)]
    public required string RegistrationNumber { get; set; }

    [MaxLength(80)]
    public required string Model { get; set; }

    public int Capacity { get; set; }
    public BusStatus Status { get; set; } = BusStatus.Active;

    [MaxLength(400)]
    public string? Description { get; set; }
}

public enum BusStatus
{
    Active,
    Maintenance,
    Inactive
}
