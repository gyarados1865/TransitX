using System.ComponentModel.DataAnnotations;

namespace TrackSure.AU.ViewModels;

public abstract class ContactInput
{
    private string? phone;

    [Required, StringLength(120)]
    public string FullName { get; set; } = "";

    [Required, EmailAddress, StringLength(256)]
    public string Email { get; set; } = "";

    [Phone, StringLength(40)]
    public string? Phone
    {
        get => phone;
        set => phone = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
