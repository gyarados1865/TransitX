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

    /// <summary>Where the driver's morning run starts and the evening run ends. Private to the driver and the office.</summary>
    public double? HomeLatitude { get; set; }
    public double? HomeLongitude { get; set; }

    /// <summary>The bus given to the driver when the office approved them; each bus has at most one driver.</summary>
    public int? BusId { get; set; }
    public Bus? Bus { get; set; }
}
