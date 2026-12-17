namespace TrackSure.AU.Services;

public sealed class TransportClock(TimeProvider timeProvider, TimeZoneInfo timeZone)
{
    public DateTimeOffset Now => TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), timeZone);
}
