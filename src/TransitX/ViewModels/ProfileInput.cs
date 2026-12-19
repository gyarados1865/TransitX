using System.ComponentModel.DataAnnotations;

namespace TransitX.ViewModels;

public sealed class ProfileInput
{
    private string? phone;

    [Required, StringLength(120), AlphabeticName]
    public string FullName { get; set; } = "";

    [ElevenDigitPhone, StringLength(11)]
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

    [Required(ErrorMessage = "Enter a new password."), StrongPassword]
    public string New { get; set; } = "";

    [Required(ErrorMessage = "Confirm the new password."), Compare(nameof(New), ErrorMessage = "The new passwords do not match.")]
    public string Confirm { get; set; } = "";
}
