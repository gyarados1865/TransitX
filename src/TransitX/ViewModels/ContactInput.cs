using System.ComponentModel.DataAnnotations;

namespace TransitX.ViewModels;

public abstract class ContactInput
{
    private string? phone;

    [Required, StringLength(120), AlphabeticName]
    public string FullName { get; set; } = "";

    [Required, EmailAddress, StringLength(256)]
    public string Email { get; set; } = "";

    [ElevenDigitPhone, StringLength(11)]
    public string? Phone
    {
        get => phone;
        set => phone = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
