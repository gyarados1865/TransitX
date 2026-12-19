using System.ComponentModel.DataAnnotations;
using TransitX.Authorization;

namespace TransitX.ViewModels;

public sealed class RegistrationInput : ContactInput
{
    [Required, StrongPassword]
    public string Password { get; set; } = "";

    [Required, StringLength(128), Compare(nameof(Password), ErrorMessage = "The passwords do not match.")]
    public string ConfirmPassword { get; set; } = "";

    [StringLength(50)]
    public string? LicenseNumber { get; set; }

    [SixDigitRegistrationNumber]
    public string? RegistrationNumber { get; set; }

    [StringLength(100)]
    public string? Department { get; set; }

    [Range(1, 8, ErrorMessage = "Enter a semester from 1 to 8.")]
    public int? Semester { get; set; }

    /// <summary>A student's home pin, chosen on the signup map. Approval gives them the nearest stop to it.</summary>
    public double? HomeLatitude { get; set; }
    public double? HomeLongitude { get; set; }

    public bool HasProfileFor(string role) => role switch
    {
        PortalRoles.Student => !string.IsNullOrWhiteSpace(RegistrationNumber) &&
                               !string.IsNullOrWhiteSpace(Department) && Semester is >= 1 and <= 8,
        PortalRoles.Driver => !string.IsNullOrWhiteSpace(LicenseNumber),
        _ => false
    };
}
