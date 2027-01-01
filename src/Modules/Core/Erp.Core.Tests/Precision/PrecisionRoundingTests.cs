using Erp.Core.Application.Precision;
using Erp.Core.Contracts;

namespace Erp.Core.Tests.Precision;

/// <summary>A10: rotunjirea respecta politica — pret cu pana la 6 zecimale, valoare si TVA la 2, inclusiv energie (macheta 07d).</summary>
public sealed class PrecisionRoundingTests
{
    private static PrecisionInfo P(byte price, byte quantity, MidpointRounding rounding = MidpointRounding.AwayFromZero) => new(price, quantity, 2, rounding);

    [Theory]
    [Trait("Criteriu", "02.01-A10")]
    [InlineData(2, "40.14")]
    [InlineData(4, "40.12")]
    [InlineData(6, "40.12")]
    public void Line_amount_rounds_price_and_quantity_first_then_the_value_to_two_decimals(byte priceDecimals, string expected)
    {
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            PrecisionRounding.LineAmount(3.25m, 12.345678m, P(priceDecimals, 3)));
    }

    [Fact]
    [Trait("Criteriu", "02.01-A10")]
    public void Energy_prices_keep_six_decimals_and_vat_is_rounded_half_away_from_zero()
    {
        var energy = P(6, 3);
        Assert.Equal(0.812345m, PrecisionRounding.Price(0.8123454m, energy));
        Assert.Equal(1234.568m, PrecisionRounding.Quantity(1234.5675m, energy));
        var value = PrecisionRounding.LineAmount(1234.568m, 0.812345m, energy);
        Assert.Equal(1002.90m, value); // 1234,568 × 0,812345 = 1002,895141
        Assert.Equal(210.61m, PrecisionRounding.Amount(value * 0.21m, energy));
        Assert.Equal(0.13m, PrecisionRounding.Amount(0.125m, energy));
        Assert.Equal(0.12m, PrecisionRounding.Amount(0.125m, P(6, 3, MidpointRounding.ToEven)));
        Assert.Equal(-0.13m, PrecisionRounding.Amount(-0.125m, energy));
    }

    [Fact]
    [Trait("Regula", "NET-14")]
    public void The_common_helpers_round_stored_values_and_indicators_half_away_from_zero_and_check_scales()
    {
        Assert.Equal(0.333333m, PrecisionRounding.Stored(1m / 3m));
        Assert.Equal(1.000001m, PrecisionRounding.Stored(1.0000005m));
        Assert.Equal(2.35m, PrecisionRounding.Round(2.345m, 2, MidpointRounding.AwayFromZero));
        Assert.Equal(2.34m, PrecisionRounding.Round(2.345m, 2, MidpointRounding.ToEven));
        Assert.Equal(12.5m, Indicator.Round(12.45m, 1));
        Assert.True(DecimalScale.Fits(1.25m, 2));
        Assert.False(DecimalScale.Fits(1.255m, 2));
    }

    [Fact]
    public void Only_dotnet_midpoint_modes_are_valid()
    {
        Assert.True(RoundingModes.IsValid(1));
        Assert.False(RoundingModes.IsValid(9));
    }

    /// <summary>Valoarea liniei pe rândurile de urmărire: suma e mereu valoarea, iar banii de rotunjire nu se adună pe ultimul rând.</summary>
    [Fact]
    [Trait("Criteriu", "R313")]
    public void The_value_of_the_line_is_shared_by_quantity_with_nothing_lost()
    {
        Assert.Equal([10m], PrecisionRounding.Shares(10m, [3m]));
        Assert.Equal([3.33m, 3.34m, 3.33m], PrecisionRounding.Shares(10m, [1m, 1m, 1m]));
        Assert.Equal([-3.33m, -3.34m, -3.33m], PrecisionRounding.Shares(-10m, [1m, 1m, 1m]));
        Assert.Equal([0.01m, 0.0133m], PrecisionRounding.Shares(0.0233m, [1m, 1m]));
        Assert.Equal([6m, 0m, 4m], PrecisionRounding.Shares(10m, [0.6m, 0.0001m, 0.3999m]));
        // Ieșirea pe mai multe loturi: cantitățile au minus, valoarea e pozitivă.
        Assert.Equal([40m, 60m], PrecisionRounding.Shares(100m, [-4m, -6m]));
        var serials = PrecisionRounding.Shares(4m, [.. Enumerable.Repeat(1m, 1000)]);
        Assert.Equal((4m, 400, 0.01m), (serials.Sum(), serials.Count(s => s > 0m), serials.Max()));
    }
}
