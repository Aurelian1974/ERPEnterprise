using Erp.Inventory.Application.Reports;
using Erp.Inventory.Domain.Costing;

namespace Erp.Inventory.Tests.Domain;

/// <summary>Sumele derivate ale Stocurilor fara pereche in SQL se rotunjesc cu modul din politica firmei (NET-14, R108): acelasi calcul da alt ban la jumatate.</summary>
public sealed class CompanyRoundingTests
{
    [Fact]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.01-A10")]
    public void Derived_amounts_follow_the_rounding_mode_of_the_company()
    {
        // 0,25 pe doua intrari egale: 0,125 fiecare; restul de rotunjire ramane pe prima.
        AllocationTarget[] halves = [new(10m, 1m, null, null, null), new(10m, 1m, null, null, null)];
        Assert.Equal([0.12m, 0.13m], LandedCostAllocator.Allocate(0.25m, AllocationBasisKind.Quantity, halves, TestPrecision.Default));
        Assert.Equal([0.13m, 0.12m], LandedCostAllocator.Allocate(0.25m, AllocationBasisKind.Quantity, halves, TestPrecision.ToEven));

        // Adaosul descarcat: 0,25 × 0,5 = 0,125; costul e restul.
        Assert.Equal((0.13m, 0.12m), Markup(TestPrecision.Default));
        Assert.Equal((0.12m, 0.13m), Markup(TestPrecision.ToEven));

        // Deprecierea pe vechime: 2,50 × 5 % = 0,125; stocul mediu: (0,10 + 0,15) / 2 = 0,125.
        Assert.Equal(0.13m, StockAgingRules.Depreciation(2.50m, 5m, TestPrecision.Default));
        Assert.Equal(0.12m, StockAgingRules.Depreciation(2.50m, 5m, TestPrecision.ToEven));
        Assert.Equal(0.13m, StockAgingRules.Average(0.10m, 0.15m, TestPrecision.Default));
        Assert.Equal(0.12m, StockAgingRules.Average(0.10m, 0.15m, TestPrecision.ToEven));

        // Motorul de cost (R112): intrarea de o bucata la costul unitar 0,125 valoreaza 0,13 sau 0,12.
        Assert.Equal(0.13m, Inbound(TestPrecision.Default));
        Assert.Equal(0.12m, Inbound(TestPrecision.ToEven));
    }

    private static decimal Inbound(Erp.Core.Contracts.PrecisionInfo amounts) =>
        CostEngine.Apply(new CostKeyState { Method = CostMethod.Average }, new CostLine(1, 1m, new DateOnly(2026, 11, 2), 1, 0.125m), amounts).Amount;

    private static (decimal Markup, decimal Cost) Markup(Erp.Core.Contracts.PrecisionInfo amounts)
    {
        var result = RetailDischargeCalculator.Discharge(0.25m, 0.5m, amounts);
        return (result.Markup, result.Cost);
    }
}
