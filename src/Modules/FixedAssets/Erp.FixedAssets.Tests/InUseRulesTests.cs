using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.InUse;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Tests;

/// <summary>Regulile pure ale darii in folosinta (02.15 M6 3.1; pasul M6.1): bucatile liniilor si nota extrabilantiera 8035.</summary>
public sealed class InUseRulesTests
{
    private static InUseIssueLineData Line(long id, decimal quantity, decimal unit, decimal amount) =>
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
    public void The_off_balance_note_has_one_in_use_value_component_per_position_with_the_person_of_each_position()
    {
        var single = InUseCalculations.Accounting(9, "OBF 000009", new DateOnly(2026, 12, 11), [Position(1, 7, 1_240m), Position(2, 7, 1_240m)],
            reversal: false, personAnalytics: true)!;
        Assert.Equal(FixedAssetDocumentTypes.InUseIssue, single.DocumentType);
        Assert.Equal(["InUseValue", "InUseValue"], single.Components.Select(c => c.Component));
        Assert.Equal([1_240m, 1_240m], single.Components.Select(c => c.AmountRon));
        Assert.Equal([12, 12], single.Components.Select(c => c.CostCenterId));
        Assert.Equal([7, 7], single.Components.Select(c => c.EmployeeId));
        Assert.Equal(FixedAssetsModule.Code, single.SourceModule);

        var many = InUseCalculations.Accounting(9, "OBF 000009", new DateOnly(2026, 12, 11), [Position(1, 7, 1_240m), Position(2, 8, 1_240m)],
            reversal: false, personAnalytics: true)!;
        // Mai multi primitori pe document: fiecare componenta are angajatul ei (plan 5.1, M6.1); fara analiticul pe persoana, niciunul.
        Assert.Equal([7, 8], many.Components.Select(c => c.EmployeeId));
        Assert.Null(many.EmployeeId);
        Assert.Null(InUseCalculations.Accounting(9, "OBF 000009", new DateOnly(2026, 12, 11), [Position(1, 7, 1_240m)], false, personAnalytics: false)!
            .Components.Single().EmployeeId);

        var reversal = InUseCalculations.Accounting(9, "OBF 000009", new DateOnly(2026, 12, 11), [Position(1, 7, 1_240m)], reversal: true, false)!;
        Assert.Equal([-1_240m], reversal.Components.Select(c => c.AmountRon));
        Assert.True(reversal.IsReversal);
        Assert.Null(InUseCalculations.Accounting(9, "OBF 000009", new DateOnly(2026, 12, 11), [Position(1, 7, 0m)], false, false));
    }

    private static InUseOperationPosition Removed(long line, int? holder, decimal value, byte? treatment = null, int? chargeEmployee = null,
        int? chargePartner = null, decimal? amount = null) =>
        new(line, 100 + line, null, 5, "Monitor", null, holder, null, 12, null, null, null, 1m, value, null, treatment, chargeEmployee, chargePartner, amount,
            null, null);

    [Fact]
    [Trait("Criteriu", "02.15-M6-A4")]
    public void The_opening_check_compares_the_total_and_with_the_person_analytic_each_person()
    {
        var day = new DateOnly(2026, 11, 30);
        IReadOnlyList<(int? EmployeeId, decimal Amount)> register = [(7, 1_000m), (8, 500m), (null, 200m)];
        IReadOnlyList<(int? EmployeeId, decimal Amount)> ledger = [(7, 900m), (8, 600m), (null, 200m)];

        // Totalul e egal (1.700): fara analitic, preluarea e echilibrata; cu analiticul pe persoana, persoanele 7 si 8 au diferente de ±100.
        Assert.True(InUseOpeningCheck.Compare(day, register, ledger, byEmployee: false) is { Balanced: true, Difference: 0m, Employees: null });
        var check = InUseOpeningCheck.Compare(day, register, ledger, byEmployee: true);
        Assert.False(check.Balanced);
        Assert.Equal([(7, 100m), (8, -100m)], check.Employees!.Select(e => (e.EmployeeId!.Value, e.Difference)));
        Assert.Contains("2 persoane", InUseOpeningCheck.Mismatch(check).Message, StringComparison.Ordinal);
        Assert.True(InUseOpeningCheck.Compare(day, register, register, byEmployee: true).Balanced);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M6-A3")]
    public void The_transfer_moves_8035_between_the_holders_only_with_the_person_analytic()
    {
        InUseOperationPosition Moved(long line, int? from, int? to, decimal value) =>
            new(line, 100 + line, 200 + line, 5, "Monitor", null, from, 3, 12, to, 4, 13, 1m, value, null, null, null, null, null, null, null);
        IReadOnlyList<InUseOperationPosition> positions = [Moved(1, 7, 8, 1_240m), Moved(2, 7, 7, 300m), Moved(3, 7, null, 50m)];

        var note = InUseOperationCalculations.TransferAccounting(6, "OBT 000006", new DateOnly(2026, 12, 12), FixedAssetDocumentTypes.InUseTransfer, positions,
            reversal: false, personAnalytics: true)!;
        // Pozitia care ramane la acelasi angajat (doar alt loc) nu are nota; restituirea la depozit trece valoarea pe 8035 fara persoana.
        Assert.Equal([("TRANSFER_OUT", 7, 1_240m), ("TRANSFER_IN", 8, 1_240m), ("TRANSFER_OUT", 7, 50m), ("TRANSFER_IN", (int?)null, 50m)],
            note.Components.Select(c => (c.OperationTypeCode!, c.EmployeeId, c.AmountRon)));
        Assert.Equal(FixedAssetDocumentTypes.InUseTransfer, note.DocumentType);

        var reversal = InUseOperationCalculations.TransferAccounting(6, "OBT 000006", new DateOnly(2026, 12, 13), FixedAssetDocumentTypes.InUseTransfer,
            positions, reversal: true, personAnalytics: true)!;
        Assert.All(reversal.Components, c => Assert.True(c.AmountRon < 0m));
        Assert.True(reversal.IsReversal);
        Assert.Null(InUseOperationCalculations.TransferAccounting(6, "OBT 000006", new DateOnly(2026, 12, 12), FixedAssetDocumentTypes.InUseTransfer,
            positions, reversal: false, personAnalytics: false));
    }

    [Theory]
    [Trait("Criteriu", "02.15-M6-A3")]
    [InlineData(3, 3_720, 3, 3_720)]
    [InlineData(3, 3_720, 1, 1_240)]
    [InlineData(3, 1_000, 1, 333.33)]
    [InlineData(3, 1_000, 5, 1_000)]
    public void The_moved_part_takes_the_whole_value_or_the_rounded_share(decimal recordQty, decimal recordValue, decimal qty, decimal expected) =>
        Assert.Equal(expected, InUseOperationCalculations.LineValue(recordQty, recordValue, qty, v => decimal.Round(v, 2, MidpointRounding.AwayFromZero)));

    [Fact]
    [Trait("Criteriu", "02.15-M6-A3")]
    public void The_write_off_credits_8035_and_the_charged_shortage_adds_4282_or_461_without_vat()
    {
        var note = InUseOperationCalculations.Accounting(4, "OBC 000004", new DateOnly(2026, 12, 11),
            [Removed(1, 7, 1_240m, 1, chargeEmployee: 7, amount: 1_500m), Removed(2, 7, 300m, 1, chargePartner: 44, amount: 200m), Removed(3, 7, 50m, 2)],
            reversal: false, personAnalytics: false)!;
        Assert.Equal(FixedAssetDocumentTypes.InUseWriteOff, note.DocumentType);
        Assert.Equal(["InUseValue", "InUseCharge", "InUseValue", "InUseCharge", "InUseValue"], note.Components.Select(c => c.Component));
        Assert.Equal([1_240m, 1_500m, 300m, 200m, 50m], note.Components.Select(c => c.AmountRon));
        Assert.Equal([null, "CHARGE_EMPLOYEE", null, "CHARGE_THIRD_PARTY", null], note.Components.Select(c => c.OperationTypeCode));
        Assert.Equal(44, note.Components[3].PartnerId);
        // Angajatul imputat e pe componenta imputarii; fara analiticul pe persoana, 8035 nu are angajat.
        Assert.Equal([null, 7, null, null, null], note.Components.Select(c => c.EmployeeId));
        Assert.Null(note.EmployeeId);
        Assert.True(InUseOperationCalculations.RequiresVatAdjustment(2));
        Assert.False(InUseOperationCalculations.RequiresVatAdjustment(3));

        var reversal = InUseOperationCalculations.Accounting(4, "OBC 000004", new DateOnly(2026, 12, 12), [Removed(1, 7, 1_240m)], reversal: true,
            personAnalytics: true)!;
        Assert.Equal([-1_240m], reversal.Components.Select(c => c.AmountRon));
        Assert.Equal(7, reversal.Components.Single().EmployeeId);
        Assert.Null(InUseOperationCalculations.Accounting(4, "OBC 000004", new DateOnly(2026, 12, 11), [Removed(1, 7, 0m, 2)], false, false));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M6-A5")]
    public void Ten_thousand_random_moves_keep_the_total_value_and_leave_no_value_without_quantity()
    {
        // Concordanta IN_USE: transferurile si restituirile (fara nota) muta valoarea intre pozitii; casarile scad soldul cu valoarea notei (8035 credit).
        var random = new Random(20261211);
        var positions = new List<(decimal Qty, decimal Value)> { (37m, 12_345.67m), (5m, 1_000m), (3m, 999.99m) };
        var ledger = positions.Sum(p => p.Value);
        for (var i = 0; i < 10_000; i++)
        {
            var index = random.Next(positions.Count);
            var (qty, value) = positions[index];
            if (qty == 0)
            {
                continue;
            }

            var moved = random.Next(1, (int)qty + 1);
            var part = InUseOperationCalculations.LineValue(qty, value, moved, v => decimal.Round(v, 2, MidpointRounding.AwayFromZero));
            Assert.InRange(part, 0m, value);
            positions[index] = (qty - moved, value - part);
            if (random.Next(10) == 0)
            {
                ledger -= part;
            }
            else
            {
                positions.Add((moved, part));
            }
        }

        Assert.Equal(ledger, positions.Sum(p => p.Value));
        Assert.DoesNotContain(positions, p => p.Qty == 0 && p.Value != 0);
    }
}
