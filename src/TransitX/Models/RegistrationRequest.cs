using System.ComponentModel.DataAnnotations;

namespace TransitX.Models;

public sealed class RegistrationRequest
{
    public int Id { get; set; }
    public required string UserId { get; set; }
    public ApplicationUser User { get; set; } = null!;
    [MaxLength(16)] public required string Role { get; set; }
    [MaxLength(50)] public required string Identifier { get; set; }
    [MaxLength(100)] public string? Department { get; set; }
    public int? Semester { get; set; }

    /// <summary>A student's home pin from signup, used to assign the nearest stop when the request is approved.</summary>
    public double? HomeLatitude { get; set; }
    public double? HomeLongitude { get; set; }
    public DateTimeOffset SubmittedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? ApprovedByUserId { get; set; }
}
