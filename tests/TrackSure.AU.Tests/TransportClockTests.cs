using TrackSure.AU.Services;
using Xunit;

namespace TrackSure.AU.Tests;

public sealed class TransportClockTests
{
    [Fact]
    public void UsesTheCampusDateAcrossMidnight()
    {
        var clock = new TransportClock(
            new FixedTimeProvider(new DateTimeOffset(2026, 12, 17, 21, 30, 0, TimeSpan.Zero)),
            TimeZoneInfo.FindSystemTimeZoneById("Asia/Karachi"));
        Assert.Equal(new DateTimeOffset(2026, 12, 18, 2, 30, 0, TimeSpan.FromHours(5)), clock.Now);
        Assert.Equal(TimeSpan.FromHours(5), clock.Now.Offset);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
