using System.ComponentModel.DataAnnotations;

namespace TransitX.Models;

public sealed class Driver
{
    public int Id { get; set; }
    public required string UserId { get; set; }
    public ApplicationUser User { get; set; } = null!;

    [MaxLength(50)]
    public required string LicenseNumber { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>The route this driver looks after; the driver may edit its stops on the map.</summary>
    public int? RouteId { get; set; }
    public TransportRoute? Route { get; set; }
}
