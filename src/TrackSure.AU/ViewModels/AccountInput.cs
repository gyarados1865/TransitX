using System.ComponentModel.DataAnnotations;
using TrackSure.AU.Authorization;

namespace TrackSure.AU.ViewModels;

public sealed class AccountInput : IValidatableObject
{
    [Required, StringLength(120)]
    public string FullName { get; set; } = "";

    [Required, EmailAddress, StringLength(256)]
    public string Email { get; set; } = "";

    [Phone, StringLength(40)]
    public string? Phone { get; set; }

    [Required, StringLength(128, MinimumLength = 12)]
    public string Password { get; set; } = "";

    public string Role { get; set; } = PortalRoles.Student;

    [StringLength(50)]
    public string? LicenseNumber { get; set; }

    [StringLength(40)]
    public string? RegistrationNumber { get; set; }

    [StringLength(100)]
    public string? Department { get; set; }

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
            if (Semester < 1)
            {
                yield return new ValidationResult("Enter a positive semester number.", [nameof(Semester)]);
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
