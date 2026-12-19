using System.ComponentModel.DataAnnotations;
using TransitX.ViewModels;
using Xunit;

namespace TransitX.Tests;

public sealed class ValidationTests
{
    [Theory]
    [InlineData("Ali Khan", true)]
    [InlineData("Jo", false)]
    [InlineData("A1i", false)]
    [InlineData("Ali-Khan", false)]
    [InlineData("123456", false)]
    [InlineData("   ", false)]
    public void FullNameAcceptsLettersAndSpacesOnlyWithThreeLettersMinimum(string value, bool expected)
    {
        var input = new RegistrationInput { FullName = value, Email = "valid@example.test", Password = "Strong1!" };
        var errors = Validate(input).Where(error => error.MemberNames.Contains(nameof(ContactInput.FullName))).ToArray();
        Assert.Equal(expected, errors.Length == 0);
    }

    [Theory]
    [InlineData("03001234567", true)]
    [InlineData("0300123456", false)]
    [InlineData("030012345678", false)]
    [InlineData("0300 1234567", false)]
    [InlineData("+923001234567", false)]
    [InlineData("04001234567", false)]
    public void PhoneMustBeExactlyElevenDigitsWhenProvided(string? value, bool expected)
    {
        var input = new RegistrationInput { FullName = "Ali Khan", Email = "valid@example.test", Phone = value, Password = "Strong1!" };
        var errors = Validate(input).Where(error => error.MemberNames.Contains(nameof(ContactInput.Phone))).ToArray();
        Assert.Equal(expected, errors.Length == 0);
    }

    [Theory]
    [InlineData("Strong1!", true)]
    [InlineData("Short1!", false)]
    [InlineData("lowercase1!", false)]
    [InlineData("UPPERCASE1!", false)]
    [InlineData("NoSpecial1", false)]
    [InlineData("NoNumber!", false)]
    public void PasswordRequiresEightCharactersAndAllCharacterClasses(string value, bool expected)
    {
        var input = new RegistrationInput { FullName = "Ali Khan", Email = "valid@example.test", Password = value };
        var errors = Validate(input).Where(error => error.MemberNames.Contains(nameof(RegistrationInput.Password))).ToArray();
        Assert.Equal(expected, errors.Length == 0);
    }

    [Theory]
    [InlineData("123456", true)]
    [InlineData("12345", false)]
    [InlineData("1234567", false)]
    [InlineData("12A456", false)]
    public void RegistrationNumberMustBeSixDigits(string value, bool expected)
    {
        var input = new StudentInput
        {
            FullName = "Ali Khan", Email = "valid@example.test", RegistrationNumber = value,
            Department = "Computing", Semester = 4, RouteId = 1
        };
        var errors = Validate(input).Where(error => error.MemberNames.Contains(nameof(StudentInput.RegistrationNumber))).ToArray();
        Assert.Equal(expected, errors.Length == 0);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(8, true)]
    [InlineData(0, false)]
    [InlineData(9, false)]
    public void SemesterMustBeBetweenOneAndEight(int value, bool expected)
    {
        var input = new StudentInput
        {
            FullName = "Ali Khan", Email = "valid@example.test", RegistrationNumber = "123456",
            Department = "Computing", Semester = value, RouteId = 1
        };
        var errors = Validate(input).Where(error => error.MemberNames.Contains(nameof(StudentInput.Semester))).ToArray();
        Assert.Equal(expected, errors.Length == 0);
    }

    private static IReadOnlyList<ValidationResult> Validate(object value)
    {
        var errors = new List<ValidationResult>();
        Validator.TryValidateObject(value, new ValidationContext(value), errors, validateAllProperties: true);
        return errors;
    }
}
