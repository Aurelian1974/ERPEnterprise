using Erp.Finance.Application.Periods;

namespace Erp.Finance.Tests.Domain;

/// <summary>Inchiderea operativa automata (02.02, C3 3.2, decizia 2): ziua setata a lunii urmatoare, setare invalida = oprita.</summary>
public sealed class AutoSoftCloseTests
{
    private static readonly DateOnly JanuaryEnd = new(2026, 1, 31);

    [Theory]
    [Trait("Criteriu", "02.02-C3-3.2")]
    [InlineData(2026, 2, 4, false)]
    [InlineData(2026, 2, 5, true)]
    [InlineData(2026, 2, 28, true)]
    [InlineData(2026, 3, 1, true)]
    [InlineData(2026, 1, 31, false)]
    public void A_month_is_due_from_the_set_day_of_the_next_month(int year, int month, int day, bool due) =>
        Assert.Equal(due, AutoSoftClose.IsDue(new DateOnly(year, month, day), 5, JanuaryEnd));

    [Theory]
    [Trait("Criteriu", "02.02-C3-3.2")]
    [InlineData("5", 5)]
    [InlineData("28", 28)]
    [InlineData("0", null)]
    [InlineData("29", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Only_days_1_to_28_turn_the_setting_on(string? value, int? day) => Assert.Equal(day, AutoSoftClose.ParseDay(value));
}
