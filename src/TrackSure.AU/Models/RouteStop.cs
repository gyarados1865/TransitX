using System.ComponentModel.DataAnnotations;

namespace TrackSure.AU.Models;

public sealed class RouteStop
{
    public int Id { get; set; }
    public int RouteId { get; set; }
    public TransportRoute Route { get; set; } = null!;

    [MaxLength(120)]
    public required string StopName { get; set; }

    [MaxLength(250)]
    public string? LocationDescription { get; set; }

    public int StopOrder { get; set; }
}
