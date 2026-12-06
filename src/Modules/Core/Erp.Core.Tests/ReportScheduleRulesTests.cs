using Erp.Core.Application.Reports;

namespace Erp.Core.Tests;

/// <summary>Cand ruleaza o programare de raport (02.01, 3.5; A4.3): ora locala Europe/Bucharest transformata in UTC.</summary>
public sealed class ReportScheduleRulesTests
{
    private static DateTime Utc(int y, int m, int d, int h, int min) => new(y, m, d, h, min, 0, DateTimeKind.Utc);

    private static DateTimeOffset At(int y, int m, int d, int h, int min) => new(Utc(y, m, d, h, min));

    [Fact]
    [Trait("Criteriu", "02.01-3.5")]
    public void Daily_runs_at_the_local_time_today_if_still_ahead_else_tomorrow()
    {
        var nine = new TimeOnly(9, 0);
        // Iarna: ora Romaniei = UTC+2. La 06:00Z (08:00 local) 09:00 local e azi; la 07:00Z (exact 09:00 local) e maine, nu azi.
        Assert.Equal(Utc(2026, 12, 6, 7, 0), ReportScheduleRules.NextRunUtc(ReportFrequencies.Daily, nine, null, null, At(2026, 12, 6, 6, 0)));
        Assert.Equal(Utc(2026, 12, 7, 7, 0), ReportScheduleRules.NextRunUtc(ReportFrequencies.Daily, nine, null, null, At(2026, 12, 6, 7, 0)));
        // Vara: UTC+3.
        Assert.Equal(Utc(2026, 7, 2, 6, 0), ReportScheduleRules.NextRunUtc(ReportFrequencies.Daily, nine, null, null, At(2026, 7, 1, 12, 0)));
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.5")]
    public void Weekly_and_monthly_pick_the_next_matching_day()
    {
        // 06.12.2026 e duminica; luni = 1.
        Assert.Equal(Utc(2026, 12, 7, 6, 0), ReportScheduleRules.NextRunUtc(ReportFrequencies.Weekly, new TimeOnly(8, 0), 1, null, At(2026, 12, 6, 7, 0)));
        Assert.Equal(Utc(2026, 12, 6, 6, 0), ReportScheduleRules.NextRunUtc(ReportFrequencies.Weekly, new TimeOnly(8, 0), 7, null, At(2026, 12, 6, 5, 0)));
        // Ziua 15 la 10:00 local, dupa 20 decembrie: 15 ianuarie.
        Assert.Equal(Utc(2027, 1, 15, 8, 0), ReportScheduleRules.NextRunUtc(ReportFrequencies.Monthly, new TimeOnly(10, 0), null, 15, At(2026, 12, 20, 7, 0)));
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.5")]
    public void A_time_that_does_not_exist_on_the_spring_forward_day_moves_one_hour_later()
    {
        // 28.03.2027: ceasurile sar de la 03:00 la 04:00; 03:30 nu exista, deci 04:30 local = 01:30Z.
        Assert.Equal(Utc(2027, 3, 28, 1, 30), ReportScheduleRules.NextRunUtc(ReportFrequencies.Daily, new TimeOnly(3, 30), null, null, At(2027, 3, 27, 12, 0)));
    }

    [Theory]
    [InlineData("09:00", true)]
    [InlineData("23:59", true)]
    [InlineData("9:00", false)]
    [InlineData("24:00", false)]
    [InlineData("", false)]
    public void The_time_has_the_HH_mm_form(string text, bool valid) => Assert.Equal(valid, ReportScheduleRules.TryParseTime(text, out _));
}
