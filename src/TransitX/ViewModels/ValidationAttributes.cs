using System.ComponentModel.DataAnnotations;

namespace TransitX.ViewModels;

/// <summary>Validates a person's name without accepting digits, dashes or punctuation.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class AlphabeticNameAttribute : ValidationAttribute
{
    public AlphabeticNameAttribute() => ErrorMessage = "Enter at least 3 letters using letters and spaces only.";

    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
    {
        if (value is null) return ValidationResult.Success;
        var name = value.ToString()?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return new ValidationResult(ErrorMessage, [validationContext.MemberName!]);
        }

        var letters = 0;
        foreach (var character in name)
        {
            if (char.IsLetter(character))
            {
                letters++;
                continue;
            }

            if (character != ' ')
            {
                return new ValidationResult(ErrorMessage, [validationContext.MemberName!]);
            }
        }

        return letters >= 3
            ? ValidationResult.Success
            : new ValidationResult(ErrorMessage, [validationContext.MemberName!]);
    }
}

/// <summary>Validates the local 11-digit phone format used by the portal.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class ElevenDigitPhoneAttribute : ValidationAttribute
{
    public ElevenDigitPhoneAttribute() => ErrorMessage = "Enter a Pakistani phone number in the format 03XXXXXXXXX.";

    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
    {
        if (value is null || string.IsNullOrWhiteSpace(value.ToString())) return ValidationResult.Success;
        var phone = value.ToString()!.Trim();
        return phone.Length == 11 && phone[0] == '0' && phone[1] == '3' &&
            phone.All(character => character is >= '0' and <= '9')
            ? ValidationResult.Success
            : new ValidationResult(ErrorMessage, [validationContext.MemberName!]);
    }
}

/// <summary>Validates the six-digit student registration number used by the portal.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class SixDigitRegistrationNumberAttribute : ValidationAttribute
{
    public SixDigitRegistrationNumberAttribute() => ErrorMessage = "Enter a 6-digit registration number.";

    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
    {
        if (value is null || string.IsNullOrWhiteSpace(value.ToString())) return ValidationResult.Success;
        var number = value.ToString()!.Trim();
        return number.Length == 6 && number.All(character => character is >= '0' and <= '9')
            ? ValidationResult.Success
            : new ValidationResult(ErrorMessage, [validationContext.MemberName!]);
    }
}

/// <summary>Requires the password policy used by new and changed accounts.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class StrongPasswordAttribute : ValidationAttribute
{
    public StrongPasswordAttribute() => ErrorMessage =
        "Use at least 8 characters with an uppercase letter, lowercase letter, number and special character.";

    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
    {
        if (value is null) return ValidationResult.Success;
        var password = value.ToString() ?? "";
        var valid = password.Length >= 8 && password.Length <= 128 &&
            password.Any(char.IsUpper) && password.Any(char.IsLower) &&
            password.Any(char.IsDigit) && password.Any(character => !char.IsLetterOrDigit(character) && !char.IsWhiteSpace(character));
        return valid ? ValidationResult.Success : new ValidationResult(ErrorMessage, [validationContext.MemberName!]);
    }
}
