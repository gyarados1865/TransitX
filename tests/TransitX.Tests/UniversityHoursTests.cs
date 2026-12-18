using TransitX.Models;
using TransitX.Services;
using Xunit;

namespace TransitX.Tests;

public sealed class UniversityHoursTests
{
    private static readonly CampusOptions Campus = new();

    [Theory]
    [InlineData(0, 5, "12:05 AM")]
    [InlineData(8, 40, "8:40 AM")]
    [InlineData(12, 0, "12:00 PM")]
    [InlineData(16, 0, "4:00 PM")]
    [InlineData(23, 59, "11:59 PM")]
    public void TimesUseTheTwelveHourClock(int hour, int minute, string expected)
    {
        Assert.Equal(expected, TimeText.Of(new TimeOnly(hour, minute)));
        Assert.Equal("–", TimeText.Of((TimeOnly?)null));
    }

    [Fact]
    public void MorningRunsArriveAtNineAndEveningRunsLeaveAtFour()
    {
        int[] legs = [600, 900, 300];
        // 30 minutes of travel and two one-minute stops: leave the first stop at 8:28 AM.
        var morning = UniversityHours.Times(TripDirection.ToCampus, legs, 60, Campus);
        Assert.Equal([new(8, 28), new(8, 38), new(8, 54)], morning.Stops);
        Assert.Equal((new TimeOnly(8, 28), new TimeOnly(9, 0)), (morning.Departure, morning.Arrival));
        var evening = UniversityHours.Times(TripDirection.FromCampus, legs, 60, Campus);
        Assert.Equal([new(16, 32), new(16, 21), new(16, 5)], evening.Stops);
        Assert.Equal((new TimeOnly(16, 0), new TimeOnly(16, 32)), (evening.Departure, evening.Arrival));
        Assert.Empty(UniversityHours.Problems(legs, 60, Campus));
    }

    [Fact]
    public void RoutesTooLongForTheHoursAreExplained()
    {
        // Exactly three hours fits both windows; a minute more does not.
        Assert.Empty(UniversityHours.Problems([10_800], 60, Campus));
        var problems = UniversityHours.Problems([10_860], 60, Campus);
        Assert.Equal(2, problems.Count);
        Assert.Contains("3 h 01 min", problems[0]);
        Assert.Contains("before 6:00 AM", problems[0]);
        Assert.Contains("after 7:00 PM", problems[1]);

        var earlier = new CampusOptions { MorningArrival = new(8, 0), EveningDeparture = new(15, 30) };
        Assert.Equal(new TimeOnly(7, 50), UniversityHours.Departure(TripDirection.ToCampus, [600], 60, earlier));
        Assert.Equal(new TimeOnly(15, 30), UniversityHours.Departure(TripDirection.FromCampus, [600], 60, earlier));
    }
}
