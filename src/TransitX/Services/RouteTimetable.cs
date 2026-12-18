using TransitX.Models;

namespace TransitX.Services;

/// <summary>
/// Works out when a bus reaches each stop. Legs run in route order: stop 1 to stop 2, and so on, with the last leg from the
/// final stop to campus. Morning runs follow that order and end at campus; return runs start at campus and visit the stops in reverse.
/// </summary>
public static class RouteTimetable
{
    public static StopTimes Build(TimeOnly departure, TripDirection direction, IReadOnlyList<int> legSeconds, int dwellSeconds)
    {
        var count = legSeconds.Count;
        var offsets = new int[count];
        int end;
        if (count == 0) return new([], departure, departure);

        if (direction == TripDirection.ToCampus)
        {
            var elapsed = 0;
            for (var index = 1; index < count; index++)
            {
                elapsed += legSeconds[index - 1];
                offsets[index] = elapsed;
                elapsed += dwellSeconds;
            }

            end = elapsed + legSeconds[count - 1];
        }
        else
        {
            var elapsed = legSeconds[count - 1];
            offsets[count - 1] = elapsed;
            for (var index = count - 2; index >= 0; index--)
            {
                elapsed += dwellSeconds + legSeconds[index];
                offsets[index] = elapsed;
            }

            end = offsets[0];
        }

        return new(offsets.Select(seconds => At(departure, seconds)).ToArray(), departure, At(departure, end));
    }

    /// <summary>Short day labels such as "Mon–Fri", "Mon, Wed, Fri" or "Every day".</summary>
    public static string Days(OperatingDays days)
    {
        if (days == (OperatingDays)127) return "Every day";
        string[] names = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];
        var set = Enumerable.Range(0, 7).Where(index => days.HasFlag((OperatingDays)(1 << index))).ToArray();
        if (set.Length == 0) return "No days";
        var consecutive = set.Length > 2 && set[^1] - set[0] == set.Length - 1;
        return consecutive ? $"{names[set[0]]}–{names[set[^1]]}" : string.Join(", ", set.Select(index => names[index]));
    }

    public static TimeOnly At(TimeOnly start, int seconds) =>
        start.Add(TimeSpan.FromMinutes(Math.Round(seconds / 60.0, MidpointRounding.AwayFromZero)));
}

/// <summary>Arrival at each stop in route order, the departure, and the arrival at the end of the run.</summary>
public sealed record StopTimes(IReadOnlyList<TimeOnly> Stops, TimeOnly Departure, TimeOnly Arrival);
