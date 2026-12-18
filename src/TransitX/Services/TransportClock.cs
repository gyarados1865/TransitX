namespace TransitX.Services;

public sealed class TransportClock(TimeProvider timeProvider, TimeZoneInfo timeZone)
{
    public DateTimeOffset Now => TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), timeZone);

    /// <summary>A stored instant shown in the transport office's time zone.</summary>
    public DateTimeOffset Local(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, timeZone);
}
