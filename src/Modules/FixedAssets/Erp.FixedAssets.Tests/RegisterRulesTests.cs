using Erp.FixedAssets.Domain;

namespace Erp.FixedAssets.Tests;

/// <summary>Regulile pure ale registrului (02.15 M2 2).</summary>
public sealed class RegisterRulesTests
{
    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    [Fact]
    [Trait("Criteriu", "02.15-M2-A3")]
    public void A_line_of_100_split_in_three_pieces_puts_the_rounding_on_the_last()
    {
        Assert.Equal([33.33m, 33.33m, 33.34m], RegisterRules.SplitValue(100m, 3, Round));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M2-A3")]
    public void Five_laptops_get_the_unit_value_each_and_the_total_is_kept()
    {
        var values = RegisterRules.SplitValue(29_450m, 5, Round);
        Assert.All(values, v => Assert.Equal(5_890m, v));
        Assert.Equal(10m, RegisterRules.SplitValue(10m, 1, Round).Single());
        Assert.Equal(200.01m, RegisterRules.SplitValue(200.01m, 7, Round).Sum());
    }

    [Theory]
    [InlineData(10_000, 4_000, 60, 24, true)]
    [InlineData(10_000, 10_000, 60, 60, true)]
    [InlineData(10_000, 10_000.01, 60, 24, false)]
    [InlineData(10_000, 4_000, 60, 61, false)]
    [InlineData(10_000, -1, 60, 0, false)]
    public void Prior_depreciation_stays_within_the_value_and_the_life(decimal value, decimal prior, int life, int months, bool valid)
    {
        Assert.Equal(valid, RegisterRules.IsPriorDepreciationValid(value, prior, life, months));
    }

    [Fact]
    public void The_period_is_the_first_day_of_the_month()
    {
        Assert.Equal(new DateOnly(2026, 3, 1), RegisterRules.PeriodOf(new DateOnly(2026, 3, 28)));
    }
}
