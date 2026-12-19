using System.ComponentModel.DataAnnotations;
using TransitX.Authorization;

namespace TransitX.ViewModels;

public sealed class AccountInput : ContactInput, IValidatableObject
{
    [Required, StrongPassword]
    public string Password { get; set; } = "";

    public string Role { get; set; } = PortalRoles.Student;

    [StringLength(50)]
    public string? LicenseNumber { get; set; }

    [SixDigitRegistrationNumber]
    public string? RegistrationNumber { get; set; }

    [StringLength(100)]
    public string? Department { get; set; }

    [Range(1, 8, ErrorMessage = "Enter a semester from 1 to 8.")]
    public int Semester { get; set; }
    public int RouteId { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Role == PortalRoles.Driver)
        {
            if (string.IsNullOrWhiteSpace(LicenseNumber))
            {
                yield return new ValidationResult("Enter a license number.", [nameof(LicenseNumber)]);
            }
        }
        else if (Role == PortalRoles.Student)
        {
            if (string.IsNullOrWhiteSpace(RegistrationNumber))
            {
                yield return new ValidationResult("Enter a registration number.", [nameof(RegistrationNumber)]);
            }
            if (string.IsNullOrWhiteSpace(Department))
            {
                yield return new ValidationResult("Enter a department.", [nameof(Department)]);
            }
            if (Semester is < 1 or > 8)
            {
                yield return new ValidationResult("Enter a semester from 1 to 8.", [nameof(Semester)]);
            }
            if (RouteId < 1)
            {
                yield return new ValidationResult("Select a route.", [nameof(RouteId)]);
            }
        }
        else
        {
            yield return new ValidationResult("Select Student or Driver.", [nameof(Role)]);
        }
    }
}
