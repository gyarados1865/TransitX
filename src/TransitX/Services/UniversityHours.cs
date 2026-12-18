using System.Globalization;
using TransitX.Models;

namespace TransitX.Services;

/// <summary>Times shown to people: 12-hour clock with AM and PM, such as "8:05 AM".</summary>
public static class TimeText
{
    public static string Of(TimeOnly time) => time.ToString("h:mm tt", CultureInfo.InvariantCulture);
    public static string Of(TimeOnly? time) => time is TimeOnly value ? Of(value) : "–";
}

/// <summary>
/// The university's fixed hours. Every morning run reaches campus at <see cref="CampusOptions.MorningArrival"/>, so its start
/// and each pickup are worked back from the planned road travel time between stops plus the wait at each stop. Every evening
/// run leaves campus at <see cref="CampusOptions.EveningDeparture"/> and each drop-off is worked forward the same way. The two
/// directions are calculated on their own.
/// </summary>
public static class UniversityHours
{
    /// <summary>Whole minutes from the first stop to campus, which is the same as from campus to the first stop.</summary>
    public static int RunMinutes(IReadOnlyList<int> legSeconds, int dwellSeconds) => legSeconds.Count == 0 ? 0
        : (int)Math.Round((legSeconds.Sum() + dwellSeconds * (legSeconds.Count - 1)) / 60.0, MidpointRounding.AwayFromZero);

    public static TimeOnly Departure(TripDirection direction, IReadOnlyList<int> legSeconds, int dwellSeconds, CampusOptions campus) =>
        direction == TripDirection.FromCampus ? campus.EveningDeparture : campus.MorningArrival.AddMinutes(-RunMinutes(legSeconds, dwellSeconds));

    /// <summary>The time at each stop in route order, the start of the run and its end.</summary>
    public static StopTimes Times(TripDirection direction, IReadOnlyList<int> legSeconds, int dwellSeconds, CampusOptions campus) =>
        RouteTimetable.Build(Departure(direction, legSeconds, dwellSeconds, campus), direction, legSeconds, dwellSeconds);

    /// <summary>Why a run cannot keep to the university's hours, or null when it can.</summary>
    public static string? Problem(TripDirection direction, IReadOnlyList<int> legSeconds, int dwellSeconds, CampusOptions campus)
    {
        var minutes = RunMinutes(legSeconds, dwellSeconds);
        if (direction == TripDirection.ToCampus)
        {
            var window = (int)(campus.MorningArrival - campus.EarliestPickup).TotalMinutes;
            return minutes <= window ? null
                : $"The morning run takes {Duration(minutes)}, so its first pickup would be before {TimeText.Of(campus.EarliestPickup)}. " +
                  $"Remove or reorder stops, or split the route, so the bus can reach campus by {TimeText.Of(campus.MorningArrival)}.";
        }

        var evening = (int)(campus.LatestDropOff - campus.EveningDeparture).TotalMinutes;
        return minutes <= evening ? null
            : $"The evening run takes {Duration(minutes)} after leaving campus at {TimeText.Of(campus.EveningDeparture)}, so its last drop-off " +
              $"would be after {TimeText.Of(campus.LatestDropOff)}. Remove or reorder stops, or split the route.";
    }

    /// <summary>Both directions' problems, morning first.</summary>
    public static IReadOnlyList<string> Problems(IReadOnlyList<int> legSeconds, int dwellSeconds, CampusOptions campus) =>
        new[] { TripDirection.ToCampus, TripDirection.FromCampus }
            .Select(direction => Problem(direction, legSeconds, dwellSeconds, campus)).OfType<string>().ToArray();

    public static string Duration(int minutes) => minutes < 60 ? $"{minutes} min" : $"{minutes / 60} h {minutes % 60:00} min";
}
