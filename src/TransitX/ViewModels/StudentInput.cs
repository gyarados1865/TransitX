using System.ComponentModel.DataAnnotations;

namespace TransitX.ViewModels;

public sealed class StudentInput : ContactInput
{
    public int Id { get; init; }

    [Required, SixDigitRegistrationNumber]
    public string RegistrationNumber { get; set; } = "";

    [Required, StringLength(100)]
    public string Department { get; set; } = "";

    [Range(1, 8, ErrorMessage = "Enter a semester from 1 to 8.")]
    public int Semester { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Select a route.")]
    public int RouteId { get; set; }
}
