using System.ComponentModel.DataAnnotations;

namespace TransitX.Models;

public sealed class Student
{
    public int Id { get; set; }
    public required string UserId { get; set; }
    public ApplicationUser User { get; set; } = null!;

    [MaxLength(40)]
    public required string RegistrationNumber { get; set; }

    [MaxLength(100)]
    public required string Department { get; set; }

    public int Semester { get; set; }
    public int RouteId { get; set; }
    public TransportRoute Route { get; set; } = null!;

    /// <summary>The home pin is private to the student. It decides the assigned stop and route.</summary>
    public double? HomeLatitude { get; set; }
    public double? HomeLongitude { get; set; }

    public int? StopId { get; set; }
    public RouteStop? Stop { get; set; }
}
