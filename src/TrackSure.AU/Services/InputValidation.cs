using System.ComponentModel.DataAnnotations;

namespace TrackSure.AU.Services;

internal static class InputValidation
{
    public static IReadOnlyList<string> GetErrors(object input)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(input, new ValidationContext(input), results, validateAllProperties: true);
        return results.Select(result => result.ErrorMessage ?? "Check the form details.").ToArray();
    }
}
