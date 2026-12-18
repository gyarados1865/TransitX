using System.ComponentModel.DataAnnotations;

namespace TransitX.ViewModels;

/// <summary>A driver's request for trips from one of their approved schedules, on one day or every operating day in a range.</summary>
public sealed class TripRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Choose one of your approved schedules.")] public int ScheduleId { get; set; }
    [Required(ErrorMessage = "Choose the first date.")] public DateOnly? From { get; set; }

    /// <summary>The last date, or null for one day.</summary>
    public DateOnly? To { get; set; }
}
