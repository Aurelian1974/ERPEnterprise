using Erp.Core.Contracts;
using Erp.Sales.Application.Credits;
using Erp.Sales.Application.Pricing;
using Erp.Sales.Contracts;

namespace Erp.Sales.Tests;

/// <summary>Discounturile, bonusul in marfa, exceptiile de pret si rabatul pe rulaj, fara baza (02.03, V2.2).</summary>
public sealed class DiscountCalculatorTests
{
    private static readonly PricingPolicy Vlad = PricingPolicy.Default with
    {
        AuthorManualCapPct = 5m,
        Levels = [new ApprovalLevelLimit(1, 15m, 35m, 5m, false), new ApprovalLevelLimit(2, 25m, 50m, 0m, true)],
    };

    [Fact]
    [Trait("Criteriu", "02.03-V2-A6")]
    public void The_order_CV_4441_gets_the_exact_values_of_the_specification()
    {
        // APA05 480 × 1,85 cu manual 8 %; CEAI05 288 × 3,30 cu PR-CEAI-NOV 12 %; APA15 360 × 3,15 cu BON-APA15 (6 la 30).
        var promo = Rule(1, "PR-CEAI-NOV", DiscountCalc.Percent, 12m, lines: [2], promotion: true);
        var bonus = Rule(2, "BON-APA15", DiscountCalc.FreeGoods, null, lines: [3]) with { BuyQty = 30m, FreeQty = 6m };
        var result = DiscountCalculator.Calculate(Request(
            Line(1, 480m, 1.85m, manual: 8m, cost: 1.21m), Line(2, 288m, 3.30m, cost: 1.94m), Line(3, 360m, 3.15m, cost: 2.05m)), [promo, bonus], Vlad);

        Assert.Equal([816.00m, 835.20m, 1134.00m, 0m], result.Lines.Select(l => l.NetAmount));
        Assert.Equal([1.70m, 2.90m, 3.15m, 0m], result.Lines.Select(l => l.UnitPrice));
        var free = result.Lines[3];
        Assert.Equal((3, 72m, 226.80m), (free.ParentLineKey, free.Qty, free.Discounts[0].Amount));
        Assert.Equal((3199.20m, 414.00m, 2785.20m), (result.ListAmount, result.DiscountAmount, result.NetAmount));

        // TVA pe cote dupa valorile liniilor: 11 % pe apa, 21 % pe ceai.
        var vat = Math.Round((816.00m + 1134.00m) * 0.11m, 2, MidpointRounding.AwayFromZero) + Math.Round(835.20m * 0.21m, 2, MidpointRounding.AwayFromZero);
        Assert.Equal((389.89m, 3175.09m), (vat, result.NetAmount + vat));

        // Exceptia 1: manual 8 % peste plafonul de 5 %, acoperit de nivelul 1 (pana la 15 %). Marja combinata a liniei 3 cu bonusul: 21,9 %.
        var exception = Assert.Single(result.Exceptions);
        Assert.Equal((1, PriceExceptionKind.ManualDiscountCap, 8m, 5m, (byte)1),
            (exception.LineKey, exception.Kind, exception.Value, exception.Limit, exception.RequiredLevel));
        Assert.Equal(1, result.RequiredApprovalLevel);
        Assert.Equal([28.8m, 33.1m, 21.9m], result.Lines.Where(l => l.ParentLineKey is null).Select(l => Math.Round(l.MarginPct!.Value, 1)));
    }

    [Theory]
    [Trait("Criteriu", "02.03-V2-A7")]
    [InlineData(true, 2.90)]
    [InlineData(false, 2.76)]
    public void An_exclusive_promotion_drops_the_other_automatic_rules(bool exclusive, double expected)
    {
        // Cu exclusivitate ramane doar promotia: 3,30 × 0,88 = 2,90. Fara: cascada dupa prioritate, 3,30 × 0,95 × 0,88 = 2,7588 → 2,76.
        var regular = Rule(1, "DR-HORECA", DiscountCalc.Percent, 5m, lines: [1], priority: 10);
        var promo = Rule(2, "PR-CEAI-NOV", DiscountCalc.Percent, 12m, lines: [1], promotion: true, priority: 20);
        var result = DiscountCalculator.Calculate(Request(Line(1, 288m, 3.30m)), [regular, promo], PricingPolicy.Default with { PromotionsExclusive = exclusive });

        Assert.Equal((decimal)expected, result.Lines[0].UnitPrice);
        Assert.Equal(exclusive ? ["PR-CEAI-NOV"] : ["DR-HORECA", "PR-CEAI-NOV"], result.Lines[0].Discounts.Select(d => d.Code));
    }

    [Theory]
    [Trait("Criteriu", "02.03-V2-A8")]
    [InlineData(1, 85.50)]
    [InlineData(2, 85.00)]
    public void Line_discounts_combine_in_cascade_or_summed(byte combination, double expected)
    {
        var rules = new[] { Rule(1, "D10", DiscountCalc.Percent, 10m, lines: [1], priority: 1), Rule(2, "D5", DiscountCalc.Percent, 5m, lines: [1], priority: 2) };
        var result = DiscountCalculator.Calculate(Request(Line(1, 1m, 100m)), rules, PricingPolicy.Default with { LineDiscountCombination = combination });

        Assert.Equal((decimal)expected, result.Lines[0].UnitPrice);
        Assert.Equal(100m - (decimal)expected, result.DiscountAmount);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V2-A9")]
    public void A_document_discount_is_allocated_to_the_lines_to_the_cent()
    {
        // 1,5 % pe 6.000,00 lei, pe trei linii cu doua cote de TVA: partile au 2 zecimale si suma lor e exact 90,00.
        var result = DiscountCalculator.Calculate(Request(Line(1, 1m, 3333.33m), Line(2, 1m, 1666.67m), Line(3, 3m, 333.3333m, priceDecimals: 4)) with
        {
            HeaderManualDiscountPct = 1.5m,
        }, [], PricingPolicy.Default);

        Assert.Equal(6000.00m, result.ListAmount);
        Assert.Equal(90.00m, result.Lines.Sum(l => l.HeaderDiscountAmount));
        Assert.All(result.Lines, l => Assert.Equal(l.HeaderDiscountAmount, Math.Round(l.HeaderDiscountAmount, 2)));
        Assert.Equal(5910.00m, result.NetAmount);
        Assert.Equal(90.00m, Assert.Single(result.HeaderDiscounts).Amount);

        // TVA-ul pe cote se calculeaza dupa repartizare: pe valorile nete ale liniilor.
        var vat11 = Math.Round(result.Lines[0].NetAmount * 0.11m, 2, MidpointRounding.AwayFromZero);
        Assert.Equal(Math.Round((3333.33m - result.Lines[0].HeaderDiscountAmount) * 0.11m, 2, MidpointRounding.AwayFromZero), vat11);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V2-A10")]
    public void The_manual_discount_over_the_cap_asks_for_the_level_that_covers_it()
    {
        // 8 % si 10 % cer nivelul 1 (pana la 15 %); 20 % cere nivelul 2; in plafon (5 %) nu e exceptie; administratorul nu cere aprobare.
        byte Level(decimal manual, PricingPolicy policy) =>
            DiscountCalculator.Calculate(Request(Line(1, 10m, 100m, manual: manual)), [], policy).RequiredApprovalLevel;

        Assert.Equal([0, 1, 1, 2], new[] { 5m, 8m, 10m, 20m }.Select(m => (int)Level(m, Vlad)));
        Assert.Equal(0, Level(20m, Vlad with { AuthorIsAdmin = true }));
        Assert.Equal(0, Level(20m, Vlad with { AuthorManualCapPct = null }));
    }

    [Theory]
    [Trait("Criteriu", "02.03-V2-A11")]
    [InlineData(2, 2)]
    [InlineData(3, 255)]
    public void A_price_below_cost_asks_for_approval_or_is_blocked(byte action, byte expectedLevel)
    {
        // Pretul scris de mana 1,00 sub costul 1,21: cu actiunea 2 cere nivelul care permite vanzarea sub cost (2), cu 3 e blocat.
        var result = DiscountCalculator.Calculate(Request(Line(1, 10m, 1.85m, cost: 1.21m) with { OverrideUnitPrice = 1.00m }), [],
            Vlad with { BelowCostAction = action, AuthorManualCapPct = null, MaxTotalDiscountPct = 100m });

        var exception = Assert.Single(result.Exceptions);
        Assert.Equal((PriceExceptionKind.BelowCost, expectedLevel), (exception.Kind, exception.RequiredLevel));
        Assert.Equal(expectedLevel == DiscountCalculator.Blocked ? 0 : expectedLevel, result.RequiredApprovalLevel);
        Assert.True(result.Lines[0].IsPriceOverridden);
    }

    [Theory]
    [InlineData(1, 0, false)]
    [InlineData(2, 1, false)]
    [InlineData(3, 255, true)]
    public void A_margin_below_the_minimum_warns_asks_for_approval_or_blocks(byte action, byte level, bool blocked)
    {
        // Cost 95 la pretul 100: marja 5 % sub minimul de 8 %, dar la limita nivelului 1 (5 %).
        var result = DiscountCalculator.Calculate(Request(Line(1, 1m, 100m, cost: 95m)), [], Vlad with { BelowMarginAction = action });

        Assert.Equal(action == 1 ? 0 : 1, result.Exceptions.Count);
        Assert.Equal(blocked ? 0 : level, result.RequiredApprovalLevel);
        Assert.Equal(blocked, result.Exceptions.Any(e => e.RequiredLevel == DiscountCalculator.Blocked));
        Assert.Equal(action == 1, result.Hints.Count == 1);
    }

    [Fact]
    public void An_optional_rule_needs_the_role_and_takes_tiers_on_the_base_quantity()
    {
        var optional = Rule(1, "OPT-VOL", DiscountCalc.Percent, null, lines: [1], kind: DiscountKind.Optional) with
        {
            TierBasis = 1, Tiers = [new DiscountTier(100m, 2m), new DiscountTier(500m, 4m)],
        };
        var line = Line(1, 50m, 12m) with { BaseQty = 600m, OptionalRuleIds = [1] };

        var result = DiscountCalculator.Calculate(Request(line), [optional], PricingPolicy.Default);
        Assert.Equal((4m, 11.52m), (result.Lines[0].Discounts[0].Pct, result.Lines[0].UnitPrice));

        var denied = Assert.Throws<ErpException>(() => DiscountCalculator.Calculate(Request(line), [optional with { UserCanAdd = false }], PricingPolicy.Default));
        Assert.Equal("SALES_DISCOUNT_NOT_ALLOWED", denied.Code);
    }

    [Fact]
    public void The_free_goods_cap_is_per_document()
    {
        // 6 la 30, cel mult 80 pe document: 360 buc dau 72, urmatoarele 60 buc doar restul de 8.
        var bonus = Rule(1, "BON", DiscountCalc.FreeGoods, null, lines: [1, 2]) with { BuyQty = 30m, FreeQty = 6m, MaxFreeQty = 80m };
        var result = DiscountCalculator.Calculate(Request(Line(1, 360m, 3.15m), Line(2, 60m, 3.15m)), [bonus], PricingPolicy.Default);

        Assert.Equal([72m, 8m], result.Lines.Where(l => l.ParentLineKey is not null).Select(l => l.Qty!.Value));
    }

    [Theory]
    [Trait("Criteriu", "02.03-V2-A15")]
    [InlineData(186420.00, true, 2, 3728.40)]
    [InlineData(250000.00, true, 3, 7500.00)]
    [InlineData(149999.99, true, 0, 0)]
    [InlineData(268900.00, false, 3, 2567.00)]
    public void The_turnover_rebate_follows_the_reached_tier(double turnover, bool retroactive, double pct, double expected)
    {
        // RB-MR-Q4: 2 % de la 150.000, 3 % de la 250.000. In trepte: (250.000 − 150.000) × 2 % + (268.900 − 250.000) × 3 % = 2.567,00.
        DiscountTier[] tiers = [new(150000m, 2m), new(250000m, 3m)];
        Assert.Equal(((decimal)pct, (decimal)expected), DiscountCalculator.Rebate((decimal)turnover, tiers, retroactive));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V6-A7")]
    public void The_rebate_settlement_is_split_on_the_vat_rates_by_their_base()
    {
        // 268.900,00 → 3 % = 8.067,00: 6.339,00 la 11 % (baza 211.300,00) si 1.728,00 la 21 % (baza 57.600,00).
        var turnover = new RebateTurnover(268900m, 0m, 0m, [new CreditPeriodBase(1, 11m, "S", null, 211300m), new CreditPeriodBase(2, 21m, "S", null, 57600m)]);
        var c = RebateCalculator.Compute(RebateBasis.NetAmount, true, [new(150000m, 2m), new(250000m, 3m)], turnover, TestPrecision.Default);

        Assert.Equal((3m, 8067.00m, 8067.00m, (decimal?)null), (c.TierPct, c.RebateAmount, c.ToGrant, c.NextThreshold));
        Assert.Equal([6339.00m, 1728.00m], c.Vat.Select(v => v.RebateAmount));

        // Rabatul deja acordat in perioada se scade; estimarea arata urmatorul prag.
        var partial = RebateCalculator.Compute(RebateBasis.NetAmount, true, [new(150000m, 2m), new(250000m, 3m)],
            new RebateTurnover(186420m, 0m, 1000m, [new CreditPeriodBase(1, 11m, "S", null, 186420m)]), TestPrecision.Default);
        Assert.Equal((2m, 3728.40m, 2728.40m, (decimal?)250000m), (partial.TierPct, partial.RebateAmount, partial.ToGrant, partial.NextThreshold));
    }

    [Fact]
    public void A_quantity_rebate_reaches_the_tier_on_the_quantity_and_applies_to_the_net_value()
    {
        var c = RebateCalculator.Compute(RebateBasis.Quantity, true, [new(1000m, 1.5m)],
            new RebateTurnover(20000m, 1200m, 0m, [new CreditPeriodBase(1, 11m, "S", null, 20000m)]), TestPrecision.Default);
        Assert.Equal((1200m, 1.5m, 300.00m), (c.Measure, c.TierPct, c.RebateAmount));
    }

    [Fact]
    public void Rebate_periods_are_calendar_periods_cut_to_the_agreement()
    {
        var (from, to) = (new DateOnly(2026, 10, 15), new DateOnly(2027, 3, 31));
        Assert.Equal((from, new DateOnly(2026, 12, 31)), RebatePeriods.Containing(new DateOnly(2026, 11, 27), RebatePeriodKind.Quarter, from, to));
        Assert.Equal((new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)), RebatePeriods.Containing(new DateOnly(2026, 11, 27), RebatePeriodKind.Month, from, to));
        Assert.Null(RebatePeriods.Containing(new DateOnly(2027, 4, 1), RebatePeriodKind.Year, from, to));
        Assert.Equal([(from, new DateOnly(2026, 12, 31))], RebatePeriods.Ended(new DateOnly(2027, 1, 5), RebatePeriodKind.Quarter, from, to));
        Assert.Empty(RebatePeriods.Ended(new DateOnly(2026, 12, 31), RebatePeriodKind.Quarter, from, to));

        // Decontul se calculeaza din ziua a 3-a a lunii de dupa perioada.
        Assert.Equal(new DateOnly(2027, 1, 3), RebatePeriods.SettlementDue(new DateOnly(2026, 12, 31), 3));
        Assert.Equal(new DateOnly(2027, 2, 3), RebatePeriods.SettlementDue(new DateOnly(2027, 1, 15), 3));
    }

    private static CalcRequest Request(params CalcLine[] lines) => new(lines, null, [], 1m, 2, MidpointRounding.AwayFromZero);

    private static CalcLine Line(int key, decimal qty, decimal list, decimal? manual = null, decimal? cost = null, byte priceDecimals = 2) =>
        new(key, key, qty, qty, list, manual, null, [], cost, null, priceDecimals);

    private static DiscountRuleData Rule(int id, string code, DiscountCalc calc, decimal? value, int[] lines, bool promotion = false, short priority = 100,
        DiscountKind kind = DiscountKind.Automatic) =>
        new(id, code, code, kind, DiscountLevel.Line, calc, value, false, null, null, promotion, null, priority, null, null, null, null, null, null, true, [],
            lines.ToHashSet());
}
