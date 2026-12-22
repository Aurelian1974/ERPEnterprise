using Erp.Finance.Domain.Declarations;

namespace Erp.Finance.Tests.Domain;

public sealed class ProfitTaxTests
{
    [Fact]
    [Trait("Criteriu", "02.02-C4-A8")]
    public void The_quarter_three_sheet_adds_non_deductible_expenses_and_protocol_over_the_limit()
    {
        // Venituri 500.000; cheltuieli 400.000, din care amenzi 3.000 (nedeductibile) si protocol 5.000 (limita: 2% x (100.000 + 5.000) = 2.100).
        var turnover = new[]
        {
            new ProfitTaxTurnover('7', 1, -500_000m), new ProfitTaxTurnover('6', 1, 392_000m), new ProfitTaxTurnover('6', 2, 3_000m),
            new ProfitTaxTurnover('6', 3, 5_000m),
        };

        var result = ProfitTax.Compute(turnover, [new ProfitTaxManualRow("CREDITS", 1_000m, "Sponsorizare, contract 12/2026")], 1, 16m, priorTax: 10_000m, TestPrecision.Default);
        var rows = result.Lines.ToDictionary(l => l.RowCode, l => l.Amount);

        Assert.Equal(100_000m, rows["RESULT"]);
        Assert.Equal(3_000m, rows["NON_DEDUCTIBLE"]);
        Assert.Equal(2_900m, rows["PROTOCOL_OVER"]);
        Assert.Equal(105_900m, rows["TAXABLE"]);
        Assert.Equal(16_944m, rows["TAX"]);
        Assert.Equal(5_944m, result.TaxDue);
        Assert.Equal("Sponsorizare, contract 12/2026", result.Lines.Single(l => l.RowCode == "CREDITS").Reason);
    }

    [Fact]
    public void Micro_enterprises_pay_on_revenues_without_non_taxable_income()
    {
        var turnover = new[] { new ProfitTaxTurnover('7', 1, -300_000m), new ProfitTaxTurnover('7', 4, -20_000m), new ProfitTaxTurnover('6', 1, 250_000m) };

        var result = ProfitTax.Compute(turnover, [], 2, 1m, priorTax: 0m, TestPrecision.Default);

        Assert.Equal(300_000m, result.Lines.Single(l => l.RowCode == "TAXABLE").Amount);
        Assert.Equal(3_000m, result.TaxDue);
    }

    [Fact]
    [Trait("Criteriu", "02.02-C4-A8")]
    public void Social_expenses_sponsorship_and_prior_losses_follow_the_versioned_rules()
    {
        // Venituri 1.000.000 (cifra de afaceri); cheltuieli 700.000, din care salarii 200.000 (641), sociale 15.000 (limita 5% x 200.000 = 10.000)
        // si sponsorizari 8.000 (nedeductibile, scazute din impozit: min(0,75% x 1.000.000 = 7.500; 20% x impozit)).
        var turnover = new[]
        {
            new ProfitTaxTurnover('7', 1, -1_000_000m), new ProfitTaxTurnover('6', 1, 677_000m), new ProfitTaxTurnover('6', 5, 15_000m),
            new ProfitTaxTurnover('6', 6, 8_000m),
        };
        var rules = new ProfitTaxRules(16m, 1m, 2m, 5m, 0.75m, 20m, 70m, 0m);

        var result = ProfitTax.Compute(turnover, [], 1, 16m, 0m, rules, new ProfitTaxBases(200_000m, 1_000_000m, 50_000m), TestPrecision.Default);
        var rows = result.Lines.ToDictionary(l => l.RowCode, l => l.Amount);

        // Rezultat 300.000 + sponsorizari 8.000 + sociale peste limita 5.000 = 313.000; pierderea de 50.000 (sub 70% din profit) → 263.000.
        Assert.Equal((300_000m, 8_000m, 5_000m, 313_000m), (rows["RESULT"], rows["NON_DEDUCTIBLE"], rows["SOCIAL_OVER"], rows["FISCAL_RESULT"]));
        Assert.Equal((50_000m, 50_000m, 263_000m, 42_080m), (rows["LOSS_AVAILABLE"], rows["LOSS"], rows["TAXABLE"], rows["TAX"]));
        Assert.Equal(7_500m, rows["SPONSORSHIP"]);
        Assert.Equal(34_580m, result.TaxDue);
    }

    [Fact]
    public void The_recovered_loss_is_capped_at_the_profit_percentage_and_a_manual_value_replaces_it()
    {
        var turnover = new[] { new ProfitTaxTurnover('7', 1, -100_000m), new ProfitTaxTurnover('6', 1, 50_000m) };
        var rules = new ProfitTaxRules(16m, 1m, 2m, 5m, 0.75m, 20m, 70m, 0m);
        var bases = new ProfitTaxBases(0m, 100_000m, 80_000m);

        Assert.Equal(35_000m, ProfitTax.Compute(turnover, [], 1, 16m, 0m, rules, bases, TestPrecision.Default).Lines.Single(l => l.RowCode == "LOSS").Amount);
        var manual = ProfitTax.Compute(turnover, [new ProfitTaxManualRow("LOSS", 10_000m, "Decizia de impunere")], 1, 16m, 0m, rules, bases, TestPrecision.Default);
        Assert.Equal(40_000m, manual.Lines.Single(l => l.RowCode == "TAXABLE").Amount);
    }

    [Fact]
    public void The_available_loss_is_recovered_oldest_first_within_its_recovery_years()
    {
        // 2019: pierdere 10.000 (7 ani, pana in 2026); 2024: pierdere 30.000 (5 ani); 2025: recuperat 12.000 (intai din 2019, apoi 2.000 din 2024).
        var history = new[]
        {
            new ProfitTaxYear(2019, -10_000m, 0m, 7), new ProfitTaxYear(2024, -30_000m, 0m, 5), new ProfitTaxYear(2025, 40_000m, 12_000m, 5),
        };

        Assert.Equal(28_000m, ProfitTax.AvailableLoss(2026, history));
        Assert.Equal(28_000m, ProfitTax.AvailableLoss(2029, history));
        Assert.Equal(0m, ProfitTax.AvailableLoss(2030, history));
    }

    [Fact]
    public void A_micro_enterprise_over_the_threshold_is_warned()
    {
        var turnover = new[] { new ProfitTaxTurnover('7', 1, -600_000m) };
        var rules = new ProfitTaxRules(16m, 1m, 2m, 5m, 0.75m, 20m, 70m, 500_000m);

        var result = ProfitTax.Compute(turnover, [], 2, 1m, 0m, rules, new ProfitTaxBases(0m, 600_000m, 0m), TestPrecision.Default);

        Assert.Equal(100_000m, result.Lines.Single(l => l.RowCode == "MICRO_EXCEEDED").Amount);
        Assert.Equal(6_000m, result.TaxDue);
    }

    [Fact]
    public void Fixed_asset_depreciation_adds_back_the_book_amount_and_deducts_the_tax_amount()
    {
        // 02.15 M3.7: amortizarea contabila 2.500 (D101 rd. 28) si cea fiscala deductibila 1.500 (rd. 11, plafonul autoturismului) → +1.000 la rezultatul fiscal.
        var turnover = new[] { new ProfitTaxTurnover('7', 1, -100_000m), new ProfitTaxTurnover('6', 1, 60_000m) };

        var with = ProfitTax.Compute(turnover, [], 1, 16m, 0m, ProfitTaxRules.Legacy, new ProfitTaxBases(0m, 0m, 0m, 2_500m, 1_500m), TestPrecision.Default);
        var rows = with.Lines.ToDictionary(l => l.RowCode, l => l.Amount);
        var without = ProfitTax.Compute(turnover, [], 1, 16m, 0m, ProfitTaxRules.Legacy, new ProfitTaxBases(0m, 0m, 0m), TestPrecision.Default);

        Assert.Equal((2_500m, 1_500m, 41_000m), (rows["DEPRECIATION_BOOK"], rows["DEPRECIATION_TAX"], rows["FISCAL_RESULT"]));
        Assert.DoesNotContain(without.Lines, l => l.RowCode.StartsWith("DEPRECIATION_", StringComparison.Ordinal));
        Assert.Equal(40_000m, without.Lines.Single(l => l.RowCode == "FISCAL_RESULT").Amount);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A4")]
    public void The_revaluation_reserve_that_became_taxable_is_added_to_the_fiscal_result()
    {
        // 02.15 M4.4: rezerva din reevaluare devenita impozabila 800 (art. 26 alin. (6), D101 rd. 8) creste rezultatul fiscal, alaturi de amortizare.
        var turnover = new[] { new ProfitTaxTurnover('7', 1, -100_000m), new ProfitTaxTurnover('6', 1, 60_000m) };

        var rows = ProfitTax.Compute(turnover, [], 1, 16m, 0m, ProfitTaxRules.Legacy, new ProfitTaxBases(0m, 0m, 0m, 2_500m, 1_500m, 800m), TestPrecision.Default)
            .Lines.ToDictionary(l => l.RowCode, l => l.Amount);
        var onlyReserve = ProfitTax.Compute(turnover, [], 1, 16m, 0m, ProfitTaxRules.Legacy, new ProfitTaxBases(0m, 0m, 0m, null, null, 800m), TestPrecision.Default)
            .Lines.ToDictionary(l => l.RowCode, l => l.Amount);

        Assert.Equal((800m, 41_800m), (rows["REVALUATION_RESERVE_TAXABLE"], rows["FISCAL_RESULT"]));
        Assert.Equal((0m, 0m, 40_800m), (onlyReserve["DEPRECIATION_BOOK"], onlyReserve["DEPRECIATION_TAX"], onlyReserve["FISCAL_RESULT"]));
    }

    [Theory]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.01-A10")]
    [InlineData(0.125, 0.12)]
    [InlineData(-0.125, -0.12)]
    public void A_negative_line_is_the_mirror_of_the_positive_one_on_a_directional_rounding_mode(double deductions, double expected)
    {
        // Randul se rotunjeste ca marime, cu semnul pus dupa (R112): pe modul 3 (in jos), -0,125 da -0,12, nu -0,13.
        var precision = TestPrecision.Default with { Rounding = MidpointRounding.ToNegativeInfinity };

        var result = ProfitTax.Compute([new ProfitTaxTurnover('7', 1, -1_000m)], [new ProfitTaxManualRow("DEDUCTIONS", (decimal)deductions, "Test")], 1, 16m, 0m, precision);

        Assert.Equal((decimal)expected, result.Lines.Single(l => l.RowCode == "DEDUCTIONS").Amount);
    }
}
