using Erp.FixedAssets.Application.Operations;

namespace Erp.FixedAssets.Tests;

/// <summary>Randurile procesului-verbal de reevaluare (plan 5.1, E12; 02.15 M4, raspunsul 6 al expertului contabil).</summary>
public sealed class RevaluationReportTests
{
    private static AssetValueChangeLineData Line(long id, short number, long assetId, decimal? fairValue, decimal? replacementCost = null) =>
        new(id, number, assetId, $"MF {assetId:000000}", $"Clădire {assetId}", 2, 1, 0, null, null, null, false, null, null, null, null, null, null, null,
            null, null, null, null, fairValue, ReplacementCost: replacementCost);

    private static AssetValueChangeBookData Book(long assetId, string book, decimal net, decimal gross = 0m, decimal depreciation = 0m,
        decimal impairment = 0m, decimal reserve = 0m) =>
        new(assetId, book, 600, 400, 0m, 0m, 0m, net, 0m, gross, impairment, depreciation, reserve);

    private static AssetValueChangeData Document(byte status, IReadOnlyList<AssetValueChangeLineData> lines, IReadOnlyList<AssetValueChangeBookData> books) =>
        new(9, 1, "MVM-REV", "ValueChange.Revaluation", ValueChangeKinds.Revaluation, status == 1 ? null : "MVM 000009", new DateOnly(2026, 12, 13),
            new DateOnly(2026, 12, 1), null, null, null, null, status, null, null, null, null, DateTime.UtcNow, 1, lines, books, [1]);

    [Fact]
    [Trait("Criteriu", "02.15-M4-A4")]
    public void The_validated_document_gives_the_net_value_before_from_the_fair_value_and_the_posted_effect()
    {
        // Net 80.000 (100.000 - 20.000) -> justa 90.000, metoda neta: brut -10.000, amortizare -20.000, rezerva +10.000.
        var document = Document(3, [Line(1, 1, 7, 90_000m), Line(2, 2, 8, null)],
            [Book(7, "BOOK", 90_000m, gross: -10_000m, depreciation: -20_000m, reserve: 10_000m), Book(7, "TAX", 85_000m), Book(8, "BOOK", 1_000m)]);

        var line = Assert.Single(RevaluationReport.FromBooks(document));

        Assert.Equal(("MF 000007", "BOOK", 80_000m, 90_000m), (line.InventoryNumber, line.BookCode, line.NetBefore, line.FairValue));
        Assert.Equal((10_000m, 0m, false), (line.ReserveDelta, line.Result, line.ZeroNet));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A4")]
    public void A_fully_depreciated_asset_is_marked_zero_net_and_keeps_the_replacement_cost()
    {
        // Net 0 -> justa 30.000 cu costul de inlocuire 120.000: brut +20.000 (100.000 -> 120.000), amortizare -10.000 (100.000 -> 90.000).
        var document = Document(3, [Line(1, 1, 7, 30_000m, replacementCost: 120_000m)],
            [Book(7, "BOOK", 30_000m, gross: 20_000m, depreciation: -10_000m, reserve: 30_000m), Book(7, "TAX", 30_000m, gross: 20_000m,
                depreciation: -10_000m, reserve: 30_000m)]);

        var lines = RevaluationReport.FromBooks(document);

        Assert.Equal(["BOOK", "TAX"], lines.Select(l => l.BookCode));
        Assert.All(lines, l => Assert.True(l.ZeroNet));
        Assert.All(lines, l => Assert.Equal(120_000m, l.ReplacementCost));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A4")]
    public void The_draft_uses_the_calculated_effect_in_line_and_book_order()
    {
        var document = Document(1, [Line(11, 2, 8, 50_000m), Line(10, 1, 7, 63_000m)], []);
        RevaluationInputRow Row(long lineId, long assetId, string book, decimal fair, decimal gross, decimal depreciation) =>
            new(lineId, assetId, $"MF {assetId:000000}", book, fair, gross, depreciation, 0m, 0m, 0m);
        var rows = new[] { Row(11, 8, "BOOK", 50_000m, 50_000m, 10_000m), Row(10, 7, "TAX", 63_000m, 100_000m, 30_000m),
            Row(10, 7, "BOOK", 63_000m, 100_000m, 30_000m) };
        var deltas = rows.Select(r => RevaluationCalculator.Compute(r, RevaluationMethods.Net, v => decimal.Round(v, 2))).ToList();

        var lines = RevaluationReport.FromPreview(document, rows, deltas);

        Assert.Equal([("MF 000007", "BOOK"), ("MF 000007", "TAX"), ("MF 000008", "BOOK")], lines.Select(l => (l.InventoryNumber, l.BookCode)));
        Assert.Equal([70_000m, 70_000m, 40_000m], lines.Select(l => l.NetBefore));
        Assert.Equal(-7_000m, lines[0].Result);
        Assert.Equal(10_000m, lines[2].ReserveDelta);
    }
}
