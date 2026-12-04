using Erp.Core.Contracts;
using Erp.Sales.Application.Quotes;

namespace Erp.Sales.Tests;

/// <summary>Calculul ofertei fara baza (02.03, V3.1): discountul manual, TVA-ul pe linie, alternativele si optionalele, valoarea maxima.</summary>
public sealed class QuoteCalculatorTests
{
    private static readonly PrecisionInfo Precision = new(2, 3, 2, MidpointRounding.AwayFromZero);

    private static QuoteCalcLine Item(decimal qty, decimal price, decimal vat, decimal discount = 0m, string? group = null, bool principal = true,
        bool optional = false) => new(true, qty, price, null, discount, vat, group, principal, optional, 2);

    [Fact]
    [Trait("Criteriu", "02.03-V3-A1")]
    public void The_OV_0197_example_has_the_totals_of_the_specification()
    {
        // APA05 24.000 × 1,80 −4 % (1,73), APA2N 18.000 × 3,05 −4 % (2,93), grupul A: piersici principala si lamaie, 9.600 × 3,22; optional 7.200 × 3,95.
        var lines = new[]
        {
            Item(24000m, 1.80m, 11m, 4m), Item(18000m, 3.05m, 11m, 4m), Item(9600m, 3.22m, 21m, group: "A"),
            Item(9600m, 3.22m, 21m, group: "A", principal: false), Item(7200m, 3.95m, 11m, optional: true),
            new QuoteCalcLine(false, 0m, null, null, 0m, 0m, null, true, false, 2),
        };

        var (results, t) = QuoteCalculator.Calculate(lines, Precision, 1m);

        Assert.Equal((1.73m, 41520m, 4567.20m), (results[0].UnitPrice, results[0].NetAmount, results[0].VatAmount));
        Assert.Equal((2.93m, 52740m), (results[1].UnitPrice, results[1].NetAmount));
        Assert.Equal((129012m, 3840m, 125172m, 16860.12m, 142032.12m, 153612m), (t.ListAmount, t.DiscountAmount, t.NetAmount, t.VatAmount, t.TotalAmount,
            t.MaxNetAmount));
        Assert.Equal((125172m, 153612m), (t.NetAmountRon, t.MaxNetAmountRon));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V3-A1")]
    public void A_written_price_wins_and_the_value_in_lei_uses_the_rate()
    {
        var (results, t) = QuoteCalculator.Calculate([new QuoteCalcLine(true, 10m, 5m, 4.5m, 10m, 21m, null, true, false, 2)], Precision, 4.9771m);
        Assert.Equal((4.5m, 45m), (results[0].UnitPrice, results[0].NetAmount));
        Assert.Equal((50m, 5m, 223.97m), (t.ListAmount, t.DiscountAmount, t.NetAmountRon));
    }

    [Theory]
    [Trait("Criteriu", "02.03-V3-A3")]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    public void A_group_needs_exactly_one_principal_and_no_optional_line(bool firstPrincipal, bool secondPrincipal, bool secondOptional)
    {
        var lines = new[] { Item(1m, 1m, 21m, group: "B", principal: firstPrincipal), Item(1m, 1m, 21m, group: "B", principal: secondPrincipal, optional: secondOptional) };
        Assert.Equal("SALES_ALTERNATIVE_MULTIPLE", Assert.Throws<ErpException>(() => QuoteCalculator.Calculate(lines, Precision, 1m)).Code);
    }
}
