using Erp.Sales.Application.Analysis;

namespace Erp.Sales.Tests;

/// <summary>Calculul extrasului de comision (02.03, V7 3.4, regula 5; exemplul 4.2): baza pe incasari, pragurile pe realizare si bonusul la tinta.</summary>
public sealed class CommissionCalculatorTests
{
    private static decimal Round(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    private static CommissionAgent Agent(byte basis, decimal? rate, decimal? target = null, decimal monthNet = 0m, decimal monthMargin = 0m, decimal? bonusPct = null,
        byte? bonusBasis = null) => new(1, "Vlad Georgescu", null, 1, "STD", basis, rate, bonusPct, bonusBasis, target, monthNet, monthMargin);

    private static CommissionInvoice Invoice(long id, decimal net, decimal margin, decimal collected) =>
        new(1, id, $"FV {id}", new DateOnly(2026, 11, 10), "Market SRL", net, margin, collected);

    [Fact]
    [Trait("Criteriu", "02.03-V7-A7")]
    public void Half_of_an_invoice_collected_brings_half_of_its_margin_into_the_base()
    {
        // Factura de 1.000,00 cu marja 300,00, incasata 50 %: baza 150,00; la 10 % comisionul e 15,00.
        var result = CommissionCalculator.Calculate(Agent(CommissionCalculator.BasisCollectedMargin, 10m), [Invoice(1, 1000m, 300m, 500m)], [], Round);
        Assert.Equal((150m, 15m, 0m), (result.BaseAmountRon, result.CommissionRon, result.BonusRon));
        Assert.Equal(150m, Assert.Single(result.Lines).BaseAmountRon);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V7-A6")]
    public void The_statement_of_the_example_is_the_collected_net_less_the_credit_note_at_eight_percent_without_bonus_under_the_target()
    {
        // CMS 0011: 31.840,00 − 412,00 = 31.428,00 × 8 % = 2.514,24; realizare 98,7 % → fara bonus. Factura neincasata nu intra.
        var agent = Agent(CommissionCalculator.BasisCollectedNet, 8m, target: 36907.80m, monthNet: 36428m, monthMargin: 9000m, bonusPct: 2m, bonusBasis: 1);
        var result = CommissionCalculator.Calculate(agent,
            [Invoice(1, 31840m, 8000m, 31840m), Invoice(2, -412m, -412m, -412m), Invoice(3, 5000m, 1000m, 0m)], [], Round);
        Assert.Equal((31428m, 2514.24m, 0m, 98.7m), (result.BaseAmountRon, result.CommissionRon, result.BonusRon, result.AchievementPct));
        Assert.Equal(2, result.Lines.Count);
    }

    [Fact]
    public void The_tier_reached_by_the_achievement_sets_the_rate_and_the_bonus_is_paid_from_the_target_up()
    {
        IReadOnlyList<CommissionTierDto> tiers = [new(0m, 5m), new(90m, 7m), new(100m, 9m)];
        var under = CommissionCalculator.Calculate(Agent(CommissionCalculator.BasisInvoicedNet, null, target: 1000m, monthNet: 950m), [Invoice(1, 950m, 200m, 950m)],
            tiers, Round);
        Assert.Equal((7m, 66.50m, 0m), (under.RatePct, under.CommissionRon, under.BonusRon));

        // La 100 % din tinta: pragul de 9 % si bonusul de 1 % din marja lunii (baza 2).
        var reached = CommissionCalculator.Calculate(Agent(CommissionCalculator.BasisInvoicedNet, null, target: 1000m, monthNet: 1000m, monthMargin: 250m, bonusPct: 1m,
            bonusBasis: 2), [Invoice(1, 1000m, 250m, 1000m)], tiers, Round);
        Assert.Equal((9m, 90m, 2.50m, 100m), (reached.RatePct, reached.CommissionRon, reached.BonusRon, reached.AchievementPct));

        // Fara tinta nu exista realizare: procentul schemei (sau primul prag), fara bonus.
        var none = CommissionCalculator.Calculate(Agent(CommissionCalculator.BasisInvoicedNet, 4m, bonusPct: 1m), [Invoice(1, 100m, 10m, 100m)], [], Round);
        Assert.Equal((4m, 4m, 0m, null), (none.RatePct, none.CommissionRon, none.BonusRon, none.AchievementPct));
    }
}
