using Erp.Core.Contracts;
using Erp.Finance.Domain.Declarations;
using Erp.Finance.Domain.Periods;
using Erp.Finance.Domain.Reporting;
using Erp.Finance.Domain.Settlement;

namespace Erp.Finance.Tests.Domain;

/// <summary>Sumele derivate ale Finantelor se rotunjesc cu modul din politica firmei (NET-14, R108): acelasi calcul da alt ban la jumatate, dupa mod.</summary>
public sealed class CompanyRoundingTests
{
    private static readonly PrecisionInfo ToEven = TestPrecision.Default with { Rounding = MidpointRounding.ToEven };

    [Fact]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.01-A10")]
    public void Derived_amounts_follow_the_rounding_mode_of_the_company()
    {
        // Valoarea contabila a jumatate dintr-un rest de 2 EUR = 0,25 lei.
        Assert.Equal(0.13m, FxCalculator.Carrying(2m, 0.25m, 1m, TestPrecision.Default));
        Assert.Equal(0.12m, FxCalculator.Carrying(2m, 0.25m, 1m, ToEven));

        // 5% din 2,50 lei profit = 0,125 lei rezerva legala.
        Assert.Equal(0.13m, LegalReserve.Propose(2.50m, 1_000m, 0m, TestPrecision.Default));
        Assert.Equal(0.12m, LegalReserve.Propose(2.50m, 1_000m, 0m, ToEven));
    }

    [Fact]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.01-A10")]
    public void Amounts_once_rounded_half_to_even_now_follow_the_company_mode()
    {
        // Randul impozitului pe profit: venituri de 0,125 lei.
        static decimal Revenues(PrecisionInfo p) => ProfitTax.Compute([new ProfitTaxTurnover('7', 1, -0.125m)], [], 1, 16m, 0m, p).Lines.Single(l => l.RowCode == "REVENUES").Amount;
        Assert.Equal(0.13m, Revenues(TestPrecision.Default));
        Assert.Equal(0.12m, Revenues(ToEven));

        // Pierderea recuperata: cel mult 50% din profitul fiscal de 0,25 lei.
        var rules = ProfitTaxRules.Legacy with { LossProfitPercent = 50m };
        static decimal Loss(ProfitTaxRules r, PrecisionInfo p) => ProfitTax.Compute([new ProfitTaxTurnover('7', 1, -0.25m)], [], 1, 16m, 0m, r, new ProfitTaxBases(0m, 0m, 10m), p)
            .Lines.Single(l => l.RowCode == "LOSS").Amount;
        Assert.Equal(0.13m, Loss(rules, TestPrecision.Default));
        Assert.Equal(0.12m, Loss(rules, ToEven));

        // Randul de raport: jumatate din rulajul de 0,25 lei.
        var rows = ReportFormula.Validate(new Dictionary<string, string> { ["A"] = "RC(701) / 2" }, ["701"]);
        Assert.Equal(0.13m, ReportFormula.Evaluate(rows, _ => 0.25m, TestPrecision.Default)["A"]);
        Assert.Equal(0.12m, ReportFormula.Evaluate(rows, _ => 0.25m, ToEven)["A"]);
    }
}
