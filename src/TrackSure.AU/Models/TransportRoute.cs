using System.ComponentModel.DataAnnotations;

namespace TrackSure.AU.Models;

public sealed class TransportRoute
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
    public ICollection<RouteStop> Stops { get; } = new List<RouteStop>();
}
