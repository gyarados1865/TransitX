using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;

namespace TransitX.Models;

public sealed class ApplicationUser : IdentityUser
{
    [MaxLength(120)]
    public required string FullName { get; set; }

    public bool IsActive { get; set; } = true;
}
