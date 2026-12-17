using System.ComponentModel.DataAnnotations;

namespace TrackSure.AU.Models;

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
}
