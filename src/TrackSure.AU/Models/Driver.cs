using System.ComponentModel.DataAnnotations;

namespace TrackSure.AU.Models;

public sealed class Driver
{
    public int Id { get; set; }
    public required string UserId { get; set; }
    public ApplicationUser User { get; set; } = null!;

    [MaxLength(50)]
    public required string LicenseNumber { get; set; }

    public bool IsActive { get; set; } = true;
}
