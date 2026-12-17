using System.ComponentModel.DataAnnotations;

namespace TransitX.Models;

public sealed class ProfilePicture
{
    public required string UserId { get; set; }
    public required byte[] Content { get; set; }

    [MaxLength(32)]
    public required string ContentType { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
