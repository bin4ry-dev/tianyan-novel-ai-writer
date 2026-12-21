using System;

namespace TY.Tests.Framework.Common;

public sealed class FixedClock : TimeProvider
{
    public static readonly DateTimeOffset Noon = new(2026, 8, 26, 12, 0, 0, TimeSpan.Zero);

    public FixedClock()
        : this(Noon)
    {
    }

    public FixedClock(DateTimeOffset now)
    {
        Now = now;
    }

    public DateTimeOffset Now { get; set; }

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override DateTimeOffset GetUtcNow()
    {
        return Now.ToUniversalTime();
    }

    public void Advance(TimeSpan span)
    {
        Now = Now.Add(span);
    }

    public void SetTimeOfDay(int hour, int minute)
    {
        Now = new DateTimeOffset(Now.Year, Now.Month, Now.Day, hour, minute, 0, TimeSpan.Zero);
    }
}
