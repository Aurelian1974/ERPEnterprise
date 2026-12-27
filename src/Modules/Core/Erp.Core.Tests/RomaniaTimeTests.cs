using Erp.Core.Contracts;
using Xunit;

namespace Erp.Core.Tests;

/// <summary>NET-29: ziua de lucru e ziua Romaniei, nu data UTC.</summary>
public sealed class RomaniaTimeTests
{
    [Theory]
    [Trait("Regula", "NET-29")]
    [InlineData("2026-12-31T21:59:00Z", "2026-12-31")] // iarna, UTC+2: 23:59
    [InlineData("2026-12-31T22:00:00Z", "2027-01-01")] // iarna: miezul noptii in Romania, inca 31 decembrie in UTC
    [InlineData("2026-06-30T20:59:00Z", "2026-06-30")] // vara, UTC+3: 23:59
    [InlineData("2026-06-30T21:00:00Z", "2026-07-01")] // vara: miezul noptii in Romania
    public void Today_is_the_calendar_day_of_Romania(string utc, string expected)
    {
        var time = new Clock(DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(DateOnly.ParseExact(expected, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), RomaniaTime.Today(time));
        Assert.Equal(DateTimeKind.Unspecified, RomaniaTime.Now(time).Kind);
    }

    [Theory]
    [Trait("Regula", "NET-29")]
    [InlineData("2026-12-31T21:20:00Z", 23)] // iarna: ultima ora a zilei
    [InlineData("2026-12-31T22:00:00Z", 0)]
    [InlineData("2026-06-30T17:59:59Z", 20)] // vara, UTC+3
    public void The_current_hour_is_a_closed_interval_of_the_Romanian_day(string utc, int hour)
    {
        var time = new Clock(DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal((new TimeSpan(hour, 0, 0), new TimeSpan(hour, 59, 59)), RomaniaTime.CurrentHour(time));
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
