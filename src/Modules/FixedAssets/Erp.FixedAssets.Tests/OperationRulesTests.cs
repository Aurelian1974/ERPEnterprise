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
}
