using System.ComponentModel.DataAnnotations;

namespace TransitX.ViewModels;

/// <summary>Which runs of a route the office assigns trips for.</summary>
public enum TripRuns
{
    Both = 0,
    Morning = 1,
    Evening = 2
}

/// <summary>The office assigning a route's morning run, evening run or both, on one day or every operating day in a range.</summary>
public sealed class TripRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Choose a route.")] public int RouteId { get; set; }
    [EnumDataType(typeof(TripRuns))] public TripRuns Runs { get; set; } = TripRuns.Both;
    [Required(ErrorMessage = "Choose the first date.")] public DateOnly? From { get; set; }

    /// <summary>The last date, or null for one day.</summary>
    public DateOnly? To { get; set; }
}
