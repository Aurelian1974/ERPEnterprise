using Erp.FixedAssets.Application.Operations;

namespace Erp.FixedAssets.Tests;

/// <summary>Regulile pure ale operatiilor M4 (02.15 M4).</summary>
public sealed class OperationRulesTests
{
    private static TransferAccountingLine Line(string? from, string? to, decimal gross, decimal depreciation = 0m, decimal impairment = 0m) =>
        new(1, 412, "MF 000412", 6, 10, from, to, gross, depreciation, impairment);

    [Fact]
    [Trait("Criteriu", "02.15-M4-A1")]
    public void The_transfer_note_moves_each_non_zero_balance_from_the_old_analytic_to_the_new_one()
    {
        var payload = TransferAccounting.Build(57, "BMF 000057", new DateOnly(2026, 11, 25), reversal: false, [Line("CJ.G01", "TM.G02", 6_000m, 1_250m)])!;

        Assert.Equal(["PlacementGrossIn", "PlacementGrossOut", "PlacementDepreciationIn", "PlacementDepreciationOut"], payload.Components.Select(c => c.Component));
        Assert.Equal(["TM.G02", "CJ.G01", "TM.G02", "CJ.G01"], payload.Components.Select(c => c.AccountAnalytic));
        Assert.Equal([6_000m, 6_000m, 1_250m, 1_250m], payload.Components.Select(c => c.AmountRon));
        Assert.False(payload.IsReversal);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A1")]
    public void The_reversal_has_the_opposite_amounts_and_a_transfer_without_lines_has_no_note()
    {
        var payload = TransferAccounting.Build(57, "BMF 000057", new DateOnly(2026, 11, 26), reversal: true, [Line("CJ.G01", null, 6_000m)])!;

        Assert.Equal([-6_000m, -6_000m], payload.Components.Select(c => c.AmountRon));
        // Un segment lipsa da analiticul gol: contul grupei, pe care Finantele il trimit in coada cand e sintetic.
        Assert.Equal(["", "CJ.G01"], payload.Components.Select(c => c.AccountAnalytic));
        Assert.True(payload.IsReversal);
        Assert.Null(TransferAccounting.Build(57, "BMF 000057", new DateOnly(2026, 11, 25), reversal: false, []));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A1")]
    public void The_allocation_note_is_a_reclassification_from_the_synthetic_account_to_the_asset_analytic()
    {
        var line = new AnalyticAllocationAccountingLine(1, 412, "MF 000412", 6, 10, "CJ.G01", 6_000m, 1_250m, 0m);
        var payload = AllocationAccounting.Build(9, new DateOnly(2026, 11, 30), reversal: false, [line])!;

        Assert.Equal(("FixedAssets.AnalyticAllocation", "REP-9"), (payload.DocumentType, payload.DocumentNumber));
        Assert.True(payload.IsReclassification);
        // ...Out cu analiticul gol: contul sintetic al grupei; ...In pe analiticul fisei.
        Assert.Equal(["CJ.G01", "", "CJ.G01", ""], payload.Components.Select(c => c.AccountAnalytic));
        Assert.Equal([-6_000m, -6_000m, -1_250m, -1_250m],
            AllocationAccounting.Build(9, new DateOnly(2026, 12, 1), reversal: true, [line])!.Components.Select(c => c.AmountRon));
        Assert.Null(AllocationAccounting.Build(9, new DateOnly(2026, 11, 30), reversal: false, []));
    }

    private static Application.Configuration.FixedAssetSettingsDto Settings(byte placement, bool custody) =>
        new(false, 1, false, 5, false, 1, false, false, 1, 1, 1, 1, false, false, "", 0, false, null, [], PlacementAccountAnalytics: placement,
            CustodyAccountAnalytics: custody);

    [Fact]
    [Trait("Criteriu", "02.15-M4-A1")]
    public void The_intake_needs_the_location_and_custody_that_the_account_analytics_ask_for()
    {
        (short, int?, int?)[] lines = [(1, 5, 7), (2, 5, null)];

        Assert.Null(Application.Intakes.IntakeAnalyticPlace.Missing(Settings(0, false), lines));
        Assert.Null(Application.Intakes.IntakeAnalyticPlace.Missing(Settings(1, false), lines));
        Assert.StartsWith("Linia 2:", Application.Intakes.IntakeAnalyticPlace.Missing(Settings(1, true), lines));
        Assert.StartsWith("Linia 1:", Application.Intakes.IntakeAnalyticPlace.Missing(Settings(2, false), [(1, null, 7)]));
        Assert.Null(Application.Intakes.IntakeAnalyticPlace.Missing(null, lines));
    }

    private static AssetValueChangeData Document(string kind) => new(22, 1, "MVM-DEP", "ValueChange.Impairment", kind, "MVM 000022", new DateOnly(2026, 11, 30),
        new DateOnly(2026, 12, 1), null, null, null, null, 3, null, null, null, null, DateTime.UtcNow, 1, [], [], [1]);

    private static PostedValueChange Posted(string movement, decimal impairment) => new(
        [new ValueChangeEffectLine(5, 1, 391, null, "MF 000391", 4, 12, null, null, null, Math.Abs(impairment))],
        [new ValueChangeEffectBook(5, 391, "BOOK", movement, 0m, 0m, impairment, 0m), new ValueChangeEffectBook(5, 391, "IFRS", movement, 0m, 0m, impairment, 0m)],
        [1]);

    [Fact]
    [Trait("Criteriu", "02.15-M4-A3")]
    public void The_impairment_note_takes_the_book_amount_and_the_reversal_note_is_positive_with_its_own_operation()
    {
        var impairment = ValueChangeAccounting.Build(Document(ValueChangeKinds.Impairment), Posted("IMPAIRMENT", 14_400m), "ValueChange.Impairment", null,
            new DateOnly(2026, 11, 30), reversal: false)!;
        var component = Assert.Single(impairment.Components);
        Assert.Equal((ValueChangeOperations.ImpairmentComponent, "IMPAIRMENT", 14_400m, 12), (component.Component, component.OperationTypeCode,
            component.AmountRon, component.CostCenterId));

        var reversal = ValueChangeAccounting.Build(Document(ValueChangeKinds.ImpairmentReversal), Posted("IMPAIRMENT_REVERSAL", -6_000m),
            "ValueChange.ImpairmentReversal", null, new DateOnly(2027, 3, 31), reversal: false)!;
        Assert.Equal(("IMPAIRMENT_REVERSAL", 6_000m), (reversal.Components.Single().OperationTypeCode, reversal.Components.Single().AmountRon));

        var storno = ValueChangeAccounting.Build(Document(ValueChangeKinds.Impairment), Posted("IMPAIRMENT", 14_400m), "ValueChange.Impairment", null,
            new DateOnly(2026, 12, 15), reversal: true)!;
        Assert.Equal(-14_400m, storno.Components.Single().AmountRon);
        Assert.True(storno.IsReversal);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("{}", true)]
    [InlineData("{\"requireJustification\":true}", true)]
    [InlineData("{\"requireJustification\":false}", false)]
    public void The_justification_is_required_unless_the_transaction_turns_it_off(string? defaults, bool required) =>
        Assert.Equal(required, ValueChangeDefaults.RequiresJustification(defaults));

    private static RevaluationInputRow Revalued(decimal fair, decimal gross, decimal depreciation, decimal impairment = 0m, decimal reserve = 0m,
        decimal prior = 0m) => new(7, 412, "MF 000412", "BOOK", fair, gross, depreciation, impairment, reserve, prior);

    private static decimal Cents(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    [Fact]
    [Trait("Criteriu", "02.15-M4-A4")]
    public void The_net_method_eliminates_the_depreciation_and_puts_the_increase_in_the_reserve()
    {
        var delta = RevaluationCalculator.Compute(Revalued(1_080_000m, 1_250_000m, 314_583.33m), RevaluationMethods.Net, Cents);

        Assert.Equal((-170_000m, -314_583.33m, 0m, 144_583.33m, 0m), (delta.GrossDelta, delta.DepreciationDelta, delta.ImpairmentDelta, delta.ReserveDelta,
            delta.Result));
        var parts = RevaluationCalculator.Components(delta, 6, 412, "MF 000412", null, reversal: false).ToList();
        Assert.Equal(["REV_DEP_OFF", "REV_RESERVE_UP"], parts.Select(p => p.OperationTypeCode));
        Assert.Equal([314_583.33m, 144_583.33m], parts.Select(p => p.AmountRon));
        Assert.Equal([-314_583.33m, -144_583.33m], RevaluationCalculator.Components(delta, 6, 412, "MF 000412", null, reversal: true).Select(p => p.AmountRon));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A4")]
    public void The_gross_method_restates_gross_and_depreciation_so_that_the_net_value_is_the_fair_value()
    {
        var delta = RevaluationCalculator.Compute(Revalued(1_080_000m, 1_250_000m, 314_583.33m), RevaluationMethods.Gross, Cents);

        var gross = 1_250_000m + delta.GrossDelta;
        var depreciation = 314_583.33m + delta.DepreciationDelta;
        Assert.Equal(Cents(1_250_000m * 1_080_000m / 935_416.67m), gross);
        Assert.Equal(1_080_000m, gross - depreciation);
        Assert.Equal((144_583.33m, 0m), (delta.ReserveDelta, delta.Result));
        Assert.Equal(["REV_DEP_ON", "REV_RESERVE_UP"], RevaluationCalculator.Components(delta, 6, 412, "MF 000412", null, false).Select(p => p.OperationTypeCode));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A4")]
    public void A_fully_depreciated_asset_takes_the_replacement_cost_as_gross_and_without_it_the_net_method()
    {
        // Raspunsul 6: fisa 60.000 amortizata complet, valoarea justa 18.000, costul de inlocuire 72.000 din raport: brut 72.000, amortizare 54.000.
        var withCost = RevaluationCalculator.Compute(Revalued(18_000m, 60_000m, 60_000m) with { ReplacementCost = 72_000m }, RevaluationMethods.Net, Cents);
        Assert.Equal((12_000m, -6_000m, 18_000m, 0m), (withCost.GrossDelta, withCost.DepreciationDelta, withCost.ReserveDelta, withCost.Result));

        // Fara costul de inlocuire: metoda neta (brutul = valoarea justa); pe o fisa cu valoare neta costul nu se foloseste.
        var without = RevaluationCalculator.Compute(Revalued(18_000m, 60_000m, 60_000m), RevaluationMethods.Gross, Cents);
        Assert.Equal((-42_000m, -60_000m, 18_000m), (without.GrossDelta, without.DepreciationDelta, without.ReserveDelta));
        var notZero = RevaluationCalculator.Compute(Revalued(50_000m, 100_000m, 60_000m) with { ReplacementCost = 120_000m }, RevaluationMethods.Net, Cents);
        Assert.Equal((-50_000m, -60_000m), (notZero.GrossDelta, notZero.DepreciationDelta));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A4")]
    public void A_decrease_consumes_the_reserve_first_and_the_rest_is_an_expense()
    {
        var delta = RevaluationCalculator.Compute(Revalued(50_000m, 100_000m, 40_000m, reserve: 5_000m), RevaluationMethods.Net, Cents);

        Assert.Equal((-50_000m, -5_000m, -5_000m), (delta.GrossDelta, delta.ReserveDelta, delta.Result));
        var parts = RevaluationCalculator.Components(delta, 6, 412, "MF 000412", 3, false).ToList();
        Assert.Equal(["REV_DEP_OFF", "REV_RESERVE_DOWN", "REV_LOSS"], parts.Select(p => p.OperationTypeCode));
        Assert.Equal(-delta.GrossDelta, parts.Sum(p => p.AmountRon));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A4")]
    public void An_increase_recovers_the_earlier_expense_before_the_reserve_and_closes_the_impairment()
    {
        var delta = RevaluationCalculator.Compute(Revalued(68_000m, 100_000m, 30_000m, impairment: 10_000m, prior: -5_000m), RevaluationMethods.Net, Cents);

        Assert.Equal((-32_000m, -30_000m, -10_000m, 3_000m, 5_000m), (delta.GrossDelta, delta.DepreciationDelta, delta.ImpairmentDelta, delta.ReserveDelta,
            delta.Result));
        Assert.Equal(["REV_DEP_OFF", "REV_IMP_OFF", "REV_RESERVE_UP", "REV_GAIN"],
            RevaluationCalculator.Components(delta, 6, 412, "MF 000412", 3, false).Select(p => p.OperationTypeCode));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A5")]
    public void The_report_import_reads_romanian_amounts_and_lists_every_bad_row()
    {
        var csv = "NrInventar;ValoareJusta;DurataRamasa;Nota\r\nMF 000009;904.000,00;;\r\nMF 000014;498000.50;240;Raport 2026\r\n\r\nMF 000022;;;\r\n"
            + "MF 000031;1000;0;\r\nMF 000009;1,00;;";
        var parsed = RevaluationImport.Parse(System.Text.Encoding.UTF8.GetBytes(csv));

        Assert.Equal([("MF 000009", 904_000m, (short?)null, (string?)null), ("MF 000014", 498_000.50m, (short?)240, "Raport 2026")],
            parsed.Rows.Select(r => (r.InventoryNumber, r.FairValue, r.RemainingLifeMonths, r.Notes)));
        Assert.Equal(3, parsed.Errors.Count);
        Assert.StartsWith("Rândul 5 (MF 000022)", parsed.Errors[0], StringComparison.Ordinal);
        Assert.StartsWith("Rândul 6 (MF 000031)", parsed.Errors[1], StringComparison.Ordinal);
        Assert.StartsWith("Rândul 7: fișa MF 000009", parsed.Errors[2], StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A5")]
    public void The_excel_report_keeps_the_inventory_number_format_and_reads_numeric_cells_independent_of_the_culture()
    {
        using var workbook = new ClosedXML.Excel.XLWorkbook();
        var sheet = workbook.AddWorksheet("Raport");
        sheet.Cell(1, 1).Value = "NrInventar";
        sheet.Cell(1, 2).Value = "ValoareJusta";
        sheet.Cell(2, 1).Value = 412;
        sheet.Cell(2, 1).Style.NumberFormat.Format = "000000";
        sheet.Cell(2, 2).Value = 904_000.5;
        sheet.Cell(2, 3).Value = 240;
        sheet.Cell(2, 4).Value = "Raport 2026";
        sheet.Cell(4, 1).Value = "MF 000014";
        sheet.Cell(4, 2).Value = "498.000,00";
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        var content = stream.ToArray();

        Assert.True(RevaluationImport.IsXlsx(content));
        Assert.False(RevaluationImport.IsXlsx("NrInventar;ValoareJusta"u8.ToArray()));
        var rows = new Erp.FixedAssets.Infrastructure.Operations.RevaluationSpreadsheet().Read(content)!;
        var parsed = RevaluationImport.ParseRows(rows);

        Assert.Empty(parsed.Errors);
        Assert.Equal([(2, "000412", 904_000.5m, (short?)240, "Raport 2026"), (4, "MF 000014", 498_000m, (short?)null, (string?)null)],
            parsed.Rows.Select(r => (r.RowNumber, r.InventoryNumber, r.FairValue, r.RemainingLifeMonths, r.Notes)));
        Assert.Null(new Erp.FixedAssets.Infrastructure.Operations.RevaluationSpreadsheet().Read([0x50, 0x4B, 0x03, 0x04, 1, 2, 3]));
        // Acelasi registru: declarat la 100 MB dezarhivat se citeste, peste 200 MB nu se mai deschide (SEC-05).
        Assert.NotNull(new Erp.FixedAssets.Infrastructure.Operations.RevaluationSpreadsheet().Read(Erp.Testing.Sql.TestArchives.Redeclared(content, 100 * 1024 * 1024)));
        Assert.Null(new Erp.FixedAssets.Infrastructure.Operations.RevaluationSpreadsheet().Read(Erp.Testing.Sql.TestArchives.Redeclared(content, 201 * 1024 * 1024)));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A5")]
    public void The_preview_splits_a_decrease_over_the_reserve_between_105_and_6813_in_the_group_note()
    {
        RevaluationInputRow Row(long line, decimal fair, decimal gross, decimal depreciation, decimal reserve) =>
            new(line, line, $"MF {line:000000}", "BOOK", fair, gross, depreciation, 0m, reserve, 0m, 1, "CLAD", "212", "2812", "2912", "105");
        var rows = new[] { Row(9, 904_000m, 1_000_000m, 187_600m, 0m), Row(22, 70_200m, 100_000m, 11_800m, 11_000m) };
        var deltas = rows.Select(r => RevaluationCalculator.Compute(r, RevaluationMethods.Net, Cents)).ToList();

        var preview = RevaluationPreview.Build(rows, deltas, lineCount: 3);

        Assert.Equal((3, 1, 1, 91_600m, 1, 18_000m), (preview.Assets, preview.WithoutValue, preview.Increases, preview.IncreaseAmount, preview.Decreases,
            preview.DecreaseAmount));
        Assert.Equal([("REV_DEP_OFF", "2812", "212", 199_400m), ("REV_RESERVE_UP", "212", "105", 91_600m), ("REV_RESERVE_DOWN", "105", "212", 11_000m),
            ("REV_LOSS", "6813", "212", 7_000m)], preview.Note.Select(n => (n.Operation, n.DebitAccount, n.CreditAccount, n.Amount)));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-4.9")]
    public void The_reclassification_note_moves_each_book_balance_from_the_old_group_to_the_new_one()
    {
        var posted = new PostedValueChange([new ValueChangeEffectLine(8, 1, 77, null, "MF 000077", 5, 12, null, null, null, null, OldAssetGroupId: 4)],
            [new ValueChangeEffectBook(8, 77, "BOOK", "RECLASS_IN", 60_000m, 5_000m, 0m, 1_000m), new ValueChangeEffectBook(8, 77, "BOOK", "RECLASS_OUT", -60_000m, -5_000m, 0m, -1_000m),
             new ValueChangeEffectBook(8, 77, "TAX", "RECLASS_IN", 60_000m, 6_000m, 0m, 0m)], [1]);

        var note = ValueChangeAccounting.Build(Document(ValueChangeKinds.Reclass), posted, "ValueChange.Reclassification", null, new DateOnly(2026, 11, 30),
            reversal: false)!;

        Assert.Equal(["ReclassGrossIn", "ReclassGrossOut", "ReclassDepreciationIn", "ReclassDepreciationOut", "ReclassReserveIn", "ReclassReserveOut"],
            note.Components.Select(c => c.Component));
        Assert.Equal([5, 4, 5, 4, 5, 4], note.Components.Select(c => c.AssetGroupId));
        Assert.Equal([60_000m, 60_000m, 5_000m, 5_000m, 1_000m, 1_000m], note.Components.Select(c => c.AmountRon));
        Assert.Null(ValueChangeAccounting.Build(Document(ValueChangeKinds.Estimate), posted, "ValueChange.UsefulLife", null, new DateOnly(2026, 11, 30), false));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A8")]
    public void Splitting_60_40_moves_the_values_of_example_4_8_with_the_rounding_on_the_last_target()
    {
        RestructureBalance[] balances =
        [
            new(290, "BOOK", 84_000m, 21_000m, 0m, 0m),
            new(290, "TAX", 84_000m, 26_250m, 0m, 0m),
        ];
        var moves = RestructureCalculator.Compute(RestructureKinds.Split, balances, [new(1, true, 60m, null), new(2, false, 40m, null)], Cents);

        Assert.Equal([(1, "BOOK", 50_400m, 12_600m), (2, "BOOK", 33_600m, 8_400m), (1, "TAX", 50_400m, 15_750m), (2, "TAX", 33_600m, 10_500m)],
            moves.Select(m => ((int)m.TargetLineNumber, m.BookCode, m.GrossDelta, m.DepreciationDelta)));

        // O treime fiecare: ultima tinta primeste diferenta, totalul ramane exact.
        var thirds = RestructureCalculator.Compute(RestructureKinds.Split, [new(5, "BOOK", 100m, 10m, 0m, 0m)],
            [new(1, false, 33.333333m, null), new(2, false, 33.333333m, null), new(3, false, 33.333334m, null)], Cents);
        Assert.Equal([33.33m, 33.33m, 33.34m], thirds.Select(m => m.GrossDelta));
        Assert.Equal(10m, thirds.Sum(m => m.DepreciationDelta));

        Assert.Equal("FA_SPLIT_SHARES_INVALID", Assert.Throws<Erp.Core.Contracts.ErpException>(() => RestructureCalculator.Compute(RestructureKinds.Split,
            balances, [new(1, false, null, 50_000m), new(2, false, null, 30_000m)], Cents)).Code);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A7")]
    public void Merging_moves_every_balance_of_every_source_to_the_single_target()
    {
        var moves = RestructureCalculator.Compute(RestructureKinds.Merge,
            [new(1, "BOOK", 18_400m, 300m, 0m, 0m), new(2, "BOOK", 9_600m, 160m, 0m, 0m), new(2, "TAX", 9_600m, 200m, 0m, 0m)],
            [new(1, false, null, null)], Cents);
        Assert.All(moves, m => Assert.Equal((short)1, m.TargetLineNumber));
        Assert.Equal(28_000m, moves.Where(m => m.BookCode == "BOOK").Sum(m => m.GrossDelta));
        Assert.Equal(200m, moves.Single(m => m.BookCode == "TAX").DepreciationDelta);
    }
}
