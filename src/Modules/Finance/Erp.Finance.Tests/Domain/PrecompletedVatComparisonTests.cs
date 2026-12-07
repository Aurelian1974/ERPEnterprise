using Erp.Finance.Domain.Declarations;

namespace Erp.Finance.Tests.Domain;

public sealed class PrecompletedVatComparisonTests
{
    [Fact]
    [Trait("Criteriu", "02.02-C4-A7")]
    public void Differences_are_flagged_only_over_both_thresholds()
    {
        var declared = new Dictionary<(string, string), decimal>
        {
            [("R9", "VAT")] = 50_000m, // 6.000 lei si 13,6% fata de P300: sub pragul procentual
            [("R24", "VAT")] = 30_000m, // 6.000 lei si 25%: peste ambele praguri
            [("R10", "VAT")] = 4_000m, // 4.000 lei si 100%: sub pragul valoric
            [("R13", "VAT")] = 5_000m, // fara P300: 5.000 lei, peste prag
        };
        var precompleted = new Dictionary<(string, string), decimal>
        {
            [("R9", "VAT")] = 44_000m, [("R24", "VAT")] = 24_000m, [("R10", "VAT")] = 8_000m, [("R12", "VAT")] = 1_000m,
        };

        var result = PrecompletedVatComparison.Compare(declared, precompleted).ToDictionary(r => r.RowCode);

        Assert.False(result["R9"].IsOverThreshold);
        Assert.True(result["R24"].IsOverThreshold);
        Assert.Equal(6_000m, result["R24"].Difference);
        Assert.False(result["R10"].IsOverThreshold);
        Assert.True(result["R13"].IsOverThreshold);
        Assert.False(result["R12"].IsOverThreshold);
        Assert.Equal(-1_000m, result["R12"].Difference);
    }

    /// <summary>O mapare de test, ca cea livrata (fin.TaxFormRowMapping): randurile vin din date, nu din cod.</summary>
    private static readonly TaxFormMapping Mapping = new(1, "11", null,
    [
        new("L-S21", "BASE", "9", 1), new("L-S21", "VAT", "9", 2), new("A-IC-B", "BASE", "5", 1), new("A-IC-B", "VAT", "5", 2),
        new("A-IC-B", "BASE", "20", 1), new("A-IC-B", "VAT", "20", 2), new("A-S21", "BASE", "24", 1), new("A-S21", "VAT", "24", 2),
        new("L-REG", "BASE", "16", 1), new("L-REG", "VAT", "16", 2), new("TOTAL", "COLLECTED", "17", 2), new("TOTAL", "DEDUCTIBLE", "31", 2),
        new("PRORATA", "VAT", "32", 2), new("CARRIED", "VAT", "42", 2), new("TOTAL", "DUE", "40", 2), new("TOTAL", "REFUND", "41", 2),
    ]);

    [Fact]
    public void Reverse_charge_purchases_fill_a_collected_and_a_deductible_row()
    {
        var lines = D300.Compute([
            new VatSummaryRow(1, "L-S21", "Livrare", 1000m, 210m, 0m),
            new VatSummaryRow(2, "A-IC-B", "AIC", 500m, 105m, 105m),
            new VatSummaryRow(2, "A-S21", "Achizitie", 100m, 21m, 21m),
        ]).Lines;

        var rows = D300Layout.Aggregate(lines, Mapping).ToDictionary(r => r.RowCode);

        Assert.Equal((1000m, 210m), (rows["9"].Base, rows["9"].Vat));
        Assert.Equal((500m, 105m), (rows["5"].Base, rows["5"].Vat));
        Assert.Equal((500m, 105m), (rows["20"].Base, rows["20"].Vat));
        Assert.Equal(315m, rows["17"].Vat);
        Assert.Equal(126m, rows["31"].Vat);
        Assert.Equal(189m, rows["40"].Vat);
        Assert.True(rows["41"].Always);
        Assert.Equal(["5", "9", "17", "20", "24", "31", "40", "41", "42"], D300Layout.Aggregate(lines, Mapping).Select(r => r.RowCode));
    }

    [Fact]
    [Trait("Criteriu", "02.02-C4.3b")]
    public void Regularizations_prorata_and_the_carried_refund_go_on_their_rows_and_change_the_balance()
    {
        // Regularizarea colectata (L-REG) intra in TVA colectata; pro-rata 60% lasa nedeductibili 40 lei din 100; soldul reportat de 500 lei se
        // scade din TVA de plata: 210 + 50 colectata, 60 + 21 deductibila, 500 reportat → 81 + 500 - 260 = 321 de rambursat.
        var computation = D300.Compute([
            new VatSummaryRow(1, "L-S21", "Livrare", 1000m, 210m, 0m),
            new VatSummaryRow(1, "L-REG", "Regularizări", 238.10m, 50m, 0m),
            new VatSummaryRow(2, "A-S21", "Achizitie", 576.19m, 121m, 81m, 40m),
        ], carriedRefund: 500m, prorataPercent: 60m);

        Assert.Equal((0m, 321m), (computation.AmountDue, computation.AmountRefundable));
        var lines = computation.Lines.ToDictionary(l => (l.RowCode, l.ColumnCode), l => l.Value);
        Assert.Equal((60m, 40m, 500m), (lines[("PRORATA", "PERCENT")], lines[("PRORATA", "VAT")], lines[("CARRIED", "VAT")]));
        var rows = D300Layout.Aggregate(computation.Lines, Mapping).ToDictionary(r => r.RowCode);
        Assert.Equal((238.10m, 50m), (rows["16"].Base, rows["16"].Vat));
        Assert.Equal((260m, 81m, 40m, 500m, 321m), (rows["17"].Vat, rows["31"].Vat, rows["32"].Vat, rows["42"].Vat, rows["41"].Vat));

        // Fara pro-rata nu apare randul ei; soldul reportat e un rand manual, propus 0.
        var plain = D300.Compute([new VatSummaryRow(1, "L-S21", "Livrare", 100m, 21m, 0m)]).Lines;
        Assert.DoesNotContain(plain, l => l.RowCode is "PRORATA");
        Assert.Contains(plain, l => l is { RowCode: "CARRIED", ColumnCode: "VAT", Value: 0m, IsManual: true });
    }

    [Fact]
    [Trait("Criteriu", "02.02-C4.2b")]
    public void Manual_rows_replace_the_proposal_in_the_totals_and_calculated_rows_are_not_manual()
    {
        // Regularizarile cerute de lege (+30 colectata, +10 deductibila) si soldul reportat corectat de contabil (100 in loc de 500 propus):
        // 210 + 30 colectata, 81 + 10 deductibila, 100 reportat → 240 - 91 - 100 = 49 de plata.
        var manual = new Dictionary<(string, string), decimal>
        {
            [("ADJUST", "COLLECTED")] = 30m, [("ADJUST", "DEDUCTIBLE")] = 10m, [("CARRIED", "VAT")] = 100m,
        };
        var computation = D300.Compute([
            new VatSummaryRow(1, "L-S21", "Livrare", 1000m, 210m, 0m),
            new VatSummaryRow(2, "A-S21", "Achizitie", 385.71m, 81m, 81m),
        ], carriedRefund: 500m, manual: manual);

        Assert.Equal((49m, 0m), (computation.AmountDue, computation.AmountRefundable));
        var lines = computation.Lines.ToDictionary(l => (l.RowCode, l.ColumnCode));
        Assert.Equal(500m, lines[("CARRIED", "VAT")].Value);
        Assert.Equal((240m, 91m), (lines[("TOTAL", "COLLECTED")].Value, lines[("TOTAL", "DEDUCTIBLE")].Value));
        Assert.Equal(["ADJUST/COLLECTED", "ADJUST/DEDUCTIBLE", "CARRIED/VAT"],
            computation.Lines.Where(l => l.IsManual).Select(l => $"{l.RowCode}/{l.ColumnCode}").Order(StringComparer.Ordinal));
    }
}
