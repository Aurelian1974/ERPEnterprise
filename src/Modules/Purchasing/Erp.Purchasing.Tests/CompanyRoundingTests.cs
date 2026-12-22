using Erp.Core.Contracts;
using Erp.Purchasing.Application.Analysis;
using Erp.Purchasing.Application.Import;
using Erp.Purchasing.Application.Invoices;

namespace Erp.Purchasing.Tests;

/// <summary>Sumele derivate ale Achizitiilor se rotunjesc cu modul din politica firmei (NET-14, R108): acelasi calcul da alt ban la jumatate, dupa mod.</summary>
public sealed class CompanyRoundingTests
{
    private static readonly PrecisionInfo ToEven = TestPrecision.Default with { Rounding = MidpointRounding.ToEven };

    [Fact]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.01-A10")]
    public void Derived_amounts_follow_the_rounding_mode_of_the_company()
    {
        // 0,25 lei pe doua linii egale: 0,125 pe prima, restul pe a doua.
        Assert.Equal([0.13m, 0.12m], ImportCostRules.Split(0.25m, [1m, 1m], TestPrecision.Default));
        Assert.Equal([0.12m, 0.13m], ImportCostRules.Split(0.25m, [1m, 1m], ToEven));

        // Diferenta de pret a potrivirii: (10,125 - 10) x 1 = 0,125 lei.
        var line = new MatchInput(1, InvoiceLineKind.Goods, "Purchasing.GoodsReceipt", 1m, 10.125m, 1m, 10m, 1m, null, 10, null);
        Assert.Equal(0.13m, InvoiceMatcher.Match(line, 0m, 0.5m, 10m, TestPrecision.Default).PriceDiffAmountRon);
        Assert.Equal(0.12m, InvoiceMatcher.Match(line, 0m, 0.5m, 10m, ToEven).PriceDiffAmountRon);
    }

    [Fact]
    [Trait("Regula", "NET-14")]
    public void Indicators_round_half_away_from_zero()
    {
        // Ponderea ABC: 1 din 800 lei = 0,125% (inainte, cu jumatatea la par, 0,12).
        var shares = AbcRules.Classify([new SpendData(1, "A", 799m, 0m, 1), new SpendData(2, "B", 1m, 0m, 1)]);
        Assert.Equal(0.13m, shares.Single(s => s.Row.Key == 2).SharePct);
    }
}
