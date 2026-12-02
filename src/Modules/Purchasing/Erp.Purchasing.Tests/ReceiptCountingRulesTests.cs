using Erp.Inventory.Contracts;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests;

/// <summary>Regulile pure ale recepției oarbe, diferențelor, comisiei și urmăririi (02.04, A4.2), fără bază de date.</summary>
public sealed class ReceiptCountingRulesTests
{
    private static readonly DateOnly Day = new(2026, 11, 27);

    private static GoodsReceiptLineDto Line(decimal? doc, decimal counted, decimal refused = 0m) =>
        new(1, 1, 10, "A", "A", 1, "BUC", 1m, doc, doc, counted, counted - refused, refused, counted - refused, 2m, 0m, 1, 11m, 0m, 0m, 0m, 2m, null, null, false, null, null, 0m);

    private static ReceiptTrackingDto Row(short seq, decimal qty, DateOnly? production, DateOnly? expiry, string? serial = null, string? lot = "L") =>
        new(seq, 1, seq, qty, qty, lot, production, expiry, serial, null, null, null, null);

    [Theory]
    [InlineData(1, DiscrepancyDecision.Claimed)]
    [InlineData(2, DiscrepancyDecision.Accepted)]
    [InlineData(3, DiscrepancyDecision.Refused)]
    [InlineData(4, DiscrepancyDecision.Refused)]
    [InlineData(5, DiscrepancyDecision.Refused)]
    public void Each_kind_has_its_default_decision(int kind, DiscrepancyDecision expected) =>
        Assert.Equal(expected, GoodsReceiptRules.DefaultDecision((DiscrepancyKind)kind));

    [Fact]
    public void Claimed_is_only_for_shortages_and_a_wrong_item_can_only_be_refused()
    {
        Assert.True(GoodsReceiptRules.DecisionAllowed(DiscrepancyKind.Shortage, DiscrepancyDecision.Claimed));
        Assert.False(GoodsReceiptRules.DecisionAllowed(DiscrepancyKind.Surplus, DiscrepancyDecision.Claimed));
        Assert.False(GoodsReceiptRules.DecisionAllowed(DiscrepancyKind.WrongItem, DiscrepancyDecision.Accepted));
        Assert.True(GoodsReceiptRules.DecisionAllowed(DiscrepancyKind.Damaged, DiscrepancyDecision.Accepted));
    }

    [Fact]
    public void A_reason_is_needed_for_manual_damage_and_for_a_decision_away_from_the_default()
    {
        Assert.True(GoodsReceiptRules.NeedsReason(DiscrepancyKind.Damaged, DiscrepancyDecision.Refused, isAuto: false));
        Assert.False(GoodsReceiptRules.NeedsReason(DiscrepancyKind.Damaged, DiscrepancyDecision.Refused, isAuto: true));
        Assert.False(GoodsReceiptRules.NeedsReason(DiscrepancyKind.Shortage, DiscrepancyDecision.Claimed, isAuto: true));
        Assert.True(GoodsReceiptRules.NeedsReason(DiscrepancyKind.ShortShelfLife, DiscrepancyDecision.Accepted, isAuto: true));
    }

    [Fact]
    public void Remaining_shelf_life_is_the_share_of_the_total_duration_left_at_receipt()
    {
        Assert.Equal(50m, GoodsReceiptRules.RemainingShelfLifePct(Day, Day.AddDays(-180), Day.AddDays(180)));
        Assert.Null(GoodsReceiptRules.RemainingShelfLifePct(Day, null, Day.AddDays(180)));
        Assert.Null(GoodsReceiptRules.RemainingShelfLifePct(Day, Day, Day));
    }

    [Fact]
    public void Compute_finds_the_shortage_the_surplus_and_the_short_shelf_life_and_keeps_earlier_decisions()
    {
        var shortage = GoodsReceiptRules.Compute(Line(100m, 96m), [], Day, 0m, []);
        Assert.Equal((DiscrepancyKind.Shortage, 4m, DiscrepancyDecision.Claimed), (shortage[0].Kind, shortage[0].Qty, shortage[0].Decision));

        var surplus = GoodsReceiptRules.Compute(Line(100m, 102m), [], Day, 0m, [new ReceiptDiscrepancyDto(9, 1, DiscrepancyKind.Surplus, 2m, DiscrepancyDecision.Refused, null, "nu", true)]);
        Assert.Equal((DiscrepancyKind.Surplus, 2m, DiscrepancyDecision.Refused, 9L), (surplus[0].Kind, surplus[0].Qty, surplus[0].Decision, surplus[0].Id));

        var tracking = new[] { Row(1, 6m, Day.AddDays(-180), Day.AddDays(180)), Row(2, 4m, Day.AddDays(-10), Day.AddDays(350)) };
        var shelf = GoodsReceiptRules.Compute(Line(10m, 10m), tracking, Day, 66m, []);
        Assert.Equal((DiscrepancyKind.ShortShelfLife, 6m), (shelf[0].Kind, shelf[0].Qty));
        Assert.Empty(GoodsReceiptRules.Compute(Line(10m, 10m), tracking, Day, 0m, []));
    }

    [Fact]
    public void A_refused_quantity_no_other_difference_explains_becomes_a_damaged_row_and_manual_rows_are_kept()
    {
        var rows = GoodsReceiptRules.Compute(Line(200m, 200m, refused: 4m), [], Day, 0m, []);
        var damaged = Assert.Single(rows);
        Assert.Equal((DiscrepancyKind.Damaged, 4m, DiscrepancyDecision.Refused, true), (damaged.Kind, damaged.Qty, damaged.Decision, damaged.IsAuto));

        var manual = new ReceiptDiscrepancyDto(3, 1, DiscrepancyKind.Damaged, 4m, DiscrepancyDecision.Refused, null, "miez strivit", false);
        var kept = GoodsReceiptRules.Compute(Line(200m, 200m, refused: 4m), [], Day, 0m, [manual]);
        Assert.Equal(manual, Assert.Single(kept));
        Assert.Equal(4m, GoodsReceiptRules.RefusedFrom(kept, 200m));
        Assert.Equal(200m, GoodsReceiptRules.RefusedFrom([manual with { Qty = 500m }], 200m));
    }

    [Fact]
    public void The_committee_is_required_by_mode_for_refused_or_claimed_differences_and_above_the_threshold()
    {
        var claimed = new[] { new ReceiptDiscrepancyDto(1, 1, DiscrepancyKind.Shortage, 12m, DiscrepancyDecision.Claimed, null, null, true) };
        var surplus = new[] { new ReceiptDiscrepancyDto(1, 1, DiscrepancyKind.Surplus, 2m, DiscrepancyDecision.Accepted, null, null, true) };
        Assert.False(GoodsReceiptRules.CommitteeRequired(0, null, 1000m, claimed));
        Assert.True(GoodsReceiptRules.CommitteeRequired(1, null, 1000m, claimed));
        Assert.False(GoodsReceiptRules.CommitteeRequired(1, 500m, 1000m, surplus));
        Assert.True(GoodsReceiptRules.CommitteeRequired(2, 500m, 1000m, surplus));
        Assert.False(GoodsReceiptRules.CommitteeRequired(2, 5000m, 1000m, surplus));
    }

    [Fact]
    public void The_quorum_needs_two_committee_members_with_the_chairperson_and_ignores_outsiders()
    {
        ReceiptCommitteeMemberDto[] committee = [new(1, CommitteeRole.Chairperson), new(2, CommitteeRole.Member), new(3, CommitteeRole.Member)];
        ReceiptReportMemberDto Member(int user, CommitteeRole role = CommitteeRole.Member) => new(user, null, null, null, role, true);
        var driver = new ReceiptReportMemberDto(null, "Vasile Rus", null, null, CommitteeRole.External, true);

        Assert.True(GoodsReceiptRules.CommitteeQuorum([Member(1, CommitteeRole.Chairperson), Member(2), driver], committee));
        Assert.False(GoodsReceiptRules.CommitteeQuorum([Member(2), Member(3), driver], committee));
        Assert.False(GoodsReceiptRules.CommitteeQuorum([Member(1, CommitteeRole.Chairperson), driver], committee));
        Assert.False(GoodsReceiptRules.CommitteeQuorum([Member(1, CommitteeRole.Chairperson), Member(9)], committee));
    }

    [Fact]
    public void Tracking_problems_follow_the_item_mode()
    {
        Assert.NotNull(GoodsReceiptRules.TrackingProblem(TrackingMode.LotAndExpiry, "A", [Row(1, 5m, null, null)]));
        Assert.Null(GoodsReceiptRules.TrackingProblem(TrackingMode.LotAndExpiry, "A", [Row(1, 5m, null, Day.AddDays(10))]));
        Assert.Null(GoodsReceiptRules.TrackingProblem(TrackingMode.Lot, "A", [Row(1, 5m, null, null)]));
        Assert.NotNull(GoodsReceiptRules.TrackingProblem(TrackingMode.Serial, "A", [Row(1, 2m, null, null, serial: "S1")]));
        Assert.NotNull(GoodsReceiptRules.TrackingProblem(TrackingMode.Serial, "A", [Row(1, 1m, null, null, serial: null)]));
        Assert.NotNull(GoodsReceiptRules.TrackingProblem(TrackingMode.Serial, "A", [Row(1, 1m, null, null, serial: "s1"), Row(2, 1m, null, null, serial: "S1")]));
        Assert.Null(GoodsReceiptRules.TrackingProblem(TrackingMode.Serial, "A", [Row(1, 1m, null, null, serial: "S1", lot: null), Row(2, 1m, null, null, serial: "S2", lot: null)]));
        // Lotul sau seria la un articol care nu le urmărește s-ar pierde în Stocuri: se refuză.
        Assert.NotNull(GoodsReceiptRules.TrackingProblem(TrackingMode.None, "A", [Row(1, 5m, null, null, lot: "Lot 1")]));
        Assert.Null(GoodsReceiptRules.TrackingProblem(TrackingMode.None, "A", [Row(1, 5m, null, null, lot: null)]));
        Assert.NotNull(GoodsReceiptRules.TrackingProblem(TrackingMode.Lot, "A", [Row(1, 1m, null, null, serial: "S1")]));
        Assert.NotNull(GoodsReceiptRules.TrackingProblem(TrackingMode.Serial, "A", [Row(1, 1m, null, null, serial: "S1", lot: "L")]));
        Assert.Null(GoodsReceiptRules.TrackingProblem(TrackingMode.SerialAndLot, "A", [Row(1, 1m, null, null, serial: "S1", lot: "L")]));
    }

    [Fact]
    public void Trimming_tracking_removes_the_marked_rows_first_then_the_tail_and_grows_the_last_row()
    {
        var rows = new[] { Row(1, 6m, Day.AddDays(-180), Day.AddDays(180), lot: "A"), Row(2, 4m, Day.AddDays(-10), Day.AddDays(350), lot: "B") };

        var marked = GoodsReceiptRules.TrimTracking(rows, 4m, r => r.LotCode == "A");
        Assert.Equal(("B", 4m), (Assert.Single(marked).LotCode, marked[0].Qty));

        var tail = GoodsReceiptRules.TrimTracking(rows, 7m);
        Assert.Equal([6m, 1m], tail.Select(t => t.Qty));

        var grown = GoodsReceiptRules.TrimTracking(rows, 12m);
        Assert.Equal([6m, 6m], grown.Select(t => t.Qty));
    }

    [Fact]
    public void The_transaction_setting_wins_over_the_company_for_blind_receipt()
    {
        Assert.True(GoodsReceiptRules.IsBlind("{\"blindReceipt\":true}", false));
        Assert.False(GoodsReceiptRules.IsBlind("{\"blindReceipt\":false}", true));
        Assert.True(GoodsReceiptRules.IsBlind(null, true));
        Assert.True(GoodsReceiptRules.IsBlind("nu e json", true));
        Assert.False(GoodsReceiptRules.IsBlind("{\"alt\":1}", false));
    }
}
