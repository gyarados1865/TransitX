using System.ComponentModel.DataAnnotations;

namespace TrackSure.AU.ViewModels;

public sealed class ProfileInput
{
    private string? phone;

    [Required, StringLength(120)]
    public string FullName { get; set; } = "";

    [Phone, StringLength(40)]
    public string? Phone
    {
        get => phone;
        set => phone = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}

public sealed class PasswordChangeInput
{
    [Required(ErrorMessage = "Enter your current password."), StringLength(128)]
    public string Current { get; set; } = "";

    [Required(ErrorMessage = "Enter a new password."), StringLength(128, MinimumLength = 12,
        ErrorMessage = "Use a new password of at least 12 characters.")]
    public string New { get; set; } = "";

    [Required(ErrorMessage = "Confirm the new password."), Compare(nameof(New), ErrorMessage = "The new passwords do not match.")]
    public string Confirm { get; set; } = "";
}
