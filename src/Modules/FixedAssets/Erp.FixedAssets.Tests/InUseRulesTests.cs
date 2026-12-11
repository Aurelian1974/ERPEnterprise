using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.InUse;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Tests;

/// <summary>Regulile pure ale darii in folosinta (02.15 M6 3.1; pasul M6.1): bucatile liniilor si nota extrabilantiera 8039.</summary>
public sealed class InUseRulesTests
{
    private static InUseIssueLineDto Line(long id, decimal quantity, decimal unit, decimal amount) =>
        new(id, (short)id, null, 5, "SC-ERG", "Scaun ergonomic", null, "BUC", quantity, unit, amount, 7, "Pop Mihai", null, null, null, null, null);

    private static InUsePositionValue Position(long id, int? employee, decimal value, int? costCenter = 12) =>
        new(id, 5, "Scaun ergonomic", employee, null, costCenter, null, 1m, value);

    [Fact]
    [Trait("Criteriu", "02.15-M6-A1")]
    public void Without_individual_numbers_each_line_is_one_position_with_its_quantity_and_value()
    {
        var pieces = InUseCalculations.Pieces([Line(1, 12m, 210m, 2_520m), Line(2, 2.5m, 10m, 25m)], individualNumbers: false, v => Math.Round(v, 2));

        Assert.Equal([(1L, (short)1, 12m, 2_520m), (2L, (short)1, 2.5m, 25m)], pieces.Select(p => (p.IssueLineId, p.Seq, p.Quantity, p.Value)));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M6-A1")]
    public void With_individual_numbers_a_line_splits_into_pieces_of_one_and_the_last_piece_takes_the_rounding_difference()
    {
        // 3 bucati la 333,333333 = 1.000,00: 333,33 + 333,33 + 333,34.
        var pieces = InUseCalculations.Pieces([Line(1, 3m, 333.333333m, 1_000m)], individualNumbers: true, v => Math.Round(v, 2));

        Assert.Equal([1m, 1m, 1m], pieces.Select(p => p.Quantity));
        Assert.Equal([333.33m, 333.33m, 333.34m], pieces.Select(p => p.Value));
        Assert.Equal([(short)1, (short)2, (short)3], pieces.Select(p => p.Seq));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M6-A1")]
    public void With_individual_numbers_a_fractional_quantity_is_refused()
    {
        var error = Assert.Throws<Erp.Core.Contracts.ErpException>(() =>
            InUseCalculations.Pieces([Line(1, 1.5m, 10m, 15m)], individualNumbers: true, v => v));

        Assert.Equal("FA_INUSE_INDIVIDUAL_QTY", error.Code);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M6-A1")]
    public void The_off_balance_note_has_one_in_use_value_component_per_position_and_the_person_analytic_only_for_a_single_employee()
    {
        var single = InUseCalculations.Accounting(9, "OBF 000009", new DateOnly(2026, 12, 11), [Position(1, 7, 1_240m), Position(2, 7, 1_240m)],
            reversal: false, personAnalytics: true)!;
        Assert.Equal(FixedAssetDocumentTypes.InUseIssue, single.DocumentType);
        Assert.Equal(["InUseValue", "InUseValue"], single.Components.Select(c => c.Component));
        Assert.Equal([1_240m, 1_240m], single.Components.Select(c => c.AmountRon));
        Assert.Equal([12, 12], single.Components.Select(c => c.CostCenterId));
        Assert.Equal(7, single.EmployeeId);
        Assert.Equal(FixedAssetsModule.Code, single.SourceModule);

        var many = InUseCalculations.Accounting(9, "OBF 000009", new DateOnly(2026, 12, 11), [Position(1, 7, 1_240m), Position(2, 8, 1_240m)],
            reversal: false, personAnalytics: true)!;
        Assert.Null(many.EmployeeId);
        Assert.Null(InUseCalculations.Accounting(9, "OBF 000009", new DateOnly(2026, 12, 11), [Position(1, 7, 1_240m)], false, personAnalytics: false)!
            .EmployeeId);

        var reversal = InUseCalculations.Accounting(9, "OBF 000009", new DateOnly(2026, 12, 11), [Position(1, 7, 1_240m)], reversal: true, false)!;
        Assert.Equal([-1_240m], reversal.Components.Select(c => c.AmountRon));
        Assert.True(reversal.IsReversal);
        Assert.Null(InUseCalculations.Accounting(9, "OBF 000009", new DateOnly(2026, 12, 11), [Position(1, 7, 0m)], false, false));
    }
}
