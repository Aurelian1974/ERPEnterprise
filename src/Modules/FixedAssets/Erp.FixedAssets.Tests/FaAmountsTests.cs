using Erp.FixedAssets.Application;

namespace Erp.FixedAssets.Tests;

// Sumele si cantitatile din raspunsurile FA ca text invariant (UI-05; plan 5.1, E19).
public sealed class FaAmountsTests
{
    [Theory]
    [InlineData("1234.5", "1234.50")]
    [InlineData("0.005", "0.01")]
    [InlineData("-0.005", "-0.01")]
    [InlineData("165000", "165000.00")]
    public void Money_has_two_decimals_invariant(string value, string expected) =>
        Assert.Equal(expected, FaAmounts.Money(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void Quantities_drop_trailing_zeros_and_null_stays_null()
    {
        Assert.Equal("2.5", FaAmounts.Qty(2.500000m));
        Assert.Equal("1", FaAmounts.Qty(1.000000m));
        Assert.Null(FaAmounts.Money((decimal?)null));
        Assert.Null(FaAmounts.Qty((decimal?)null));
    }
}
