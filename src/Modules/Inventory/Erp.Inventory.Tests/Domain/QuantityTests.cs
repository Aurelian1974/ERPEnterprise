using Erp.Inventory.Domain;

namespace Erp.Inventory.Tests.Domain;

/// <summary>Cantitatea primita ca text (NET-25): sase zecimale si plaja coloanei decimal(19,6), prin ajutorul comun TextDecimal.</summary>
public sealed class QuantityTests
{
    [Theory]
    [Trait("Regula", "NET-25")]
    [InlineData("1.123456", true)]
    [InlineData(" -1.5 ", true)]
    [InlineData("1.1234567", false)]
    [InlineData("9999999999999.999999", true)]
    [InlineData("10000000000000", false)]
    [InlineData("-10000000000000", false)]
    [InlineData("1,000", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void A_quantity_has_at_most_six_decimals_and_fits_the_column(string? text, bool accepted) =>
        Assert.Equal(accepted, Quantity.TryParse(text, out _));

    [Theory]
    [Trait("Regula", "NET-25")]
    [InlineData(null, true)]
    [InlineData("  ", true)]
    [InlineData("2.5", true)]
    [InlineData("-2.5", false)]
    [InlineData("abc", false)]
    public void An_optional_quantity_is_empty_or_valid_and_not_negative(string? text, bool valid) =>
        Assert.Equal(valid, Quantity.IsValidOptional(text));
}
