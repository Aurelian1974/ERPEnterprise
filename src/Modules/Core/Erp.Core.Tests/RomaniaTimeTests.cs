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

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
