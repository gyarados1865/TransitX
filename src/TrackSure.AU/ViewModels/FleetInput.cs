using System.ComponentModel.DataAnnotations;
using TrackSure.AU.Models;

namespace TrackSure.AU.ViewModels;

public sealed class DriverInput
{
    public int Id { get; init; }
    [Required, StringLength(120)] public string FullName { get; set; } = "";
    [Required, EmailAddress, StringLength(256)] public string Email { get; set; } = "";
    [Phone, StringLength(40)] public string? Phone { get; set; }
    [Required, StringLength(50)] public string LicenseNumber { get; set; } = "";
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
