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

    /// <summary>The route the transport office assigned to this driver; at most one driver has each route.</summary>
    public int? RouteId { get; set; }
    public TransportRoute? Route { get; set; }

    /// <summary>The bus given to the driver when the office approved them; each bus has at most one driver.</summary>
    public int? BusId { get; set; }
    public Bus? Bus { get; set; }
}
