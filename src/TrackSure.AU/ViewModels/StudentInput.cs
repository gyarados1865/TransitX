using System.ComponentModel.DataAnnotations;

namespace TrackSure.AU.ViewModels;

public sealed class StudentInput
{
    public int Id { get; init; }

    [Required, StringLength(120)]
    public string FullName { get; set; } = "";

    [Required, EmailAddress, StringLength(256)]
    public string Email { get; set; } = "";

    [Phone, StringLength(40)]
    public string? Phone { get; set; }

    [Required, StringLength(40)]
    public string RegistrationNumber { get; set; } = "";

    [Required, StringLength(100)]
    public string Department { get; set; } = "";

    [Range(1, int.MaxValue, ErrorMessage = "Enter a positive semester number.")]
    public int Semester { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Select a route.")]
    public int RouteId { get; set; }
}
