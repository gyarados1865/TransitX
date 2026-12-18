using System.ComponentModel.DataAnnotations;
using TransitX.Models;

namespace TransitX.ViewModels;

public sealed class DriverInput : ContactInput
{
    public int Id { get; init; }
    [Required, StringLength(50)] public string LicenseNumber { get; set; } = "";

    /// <summary>The bus the driver drives; 0 for none. Drivers plan their own route, so the office does not assign one.</summary>
    public int BusId { get; set; }
}

public sealed class BusInput
{
    public int Id { get; init; }
    [Required, StringLength(40)] public string RegistrationNumber { get; set; } = "";
    [Required, StringLength(80)] public string Model { get; set; } = "";
    [Range(1, int.MaxValue, ErrorMessage = "Enter a positive bus capacity.")] public int Capacity { get; set; }
    [EnumDataType(typeof(BusStatus))] public BusStatus Status { get; set; }
    [StringLength(400)] public string? Description { get; set; }
}
