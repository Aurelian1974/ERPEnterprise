using Erp.Finance.Domain;

namespace Erp.Finance.Tests.Domain;

/// <summary>Suma primita ca text (NET-25): doua zecimale si plaja coloanei decimal(19,2), prin ajutorul comun TextDecimal.</summary>
public sealed class MoneyLimitTests
{
    [Theory]
    [Trait("Regula", "NET-25")]
    [InlineData("10.25", true)]
    [InlineData(" -10.20 ", true)]
    [InlineData("10.255", false)]
    [InlineData("99999999999999999.99", true)]
    [InlineData("100000000000000000", false)]
    [InlineData("-100000000000000000", false)]
    [InlineData("1,000.00", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void An_amount_has_at_most_two_decimals_and_fits_the_column(string? text, bool accepted) =>
        Assert.Equal(accepted, Money.TryParse(text, out _));

    [Fact]
    [Trait("Regula", "NET-25")]
    public void The_optional_amount_is_null_for_a_refused_text()
    {
        Assert.Equal(10.25m, Money.ParseOptional("10.25"));
        Assert.Null(Money.ParseOptional("10.255"));
        Assert.Null(Money.ParseOptional(null));
    }
}
