using Erp.Core.Contracts;
using Erp.Purchasing.Application.Invoices;

namespace Erp.Purchasing.Tests;

/// <summary>Cât a corectat factura pentru diferența față de NIR și cât se întoarce din corecție (02.04, A5 4.4 și 4.11; R217).</summary>
[Trait("Criteriu", "02.04-A5-4.11")]
public sealed class InvoiceCorrectionRulesTests
{
    private static InvoiceMatchDto Match(InvoiceMatchResult result, MatchDecision? decision, decimal qtyDiff = 0m, decimal priceDiffRon = 0m, long? receiptLineId = 10) =>
        new(1, 1, null, receiptLineId, 6m, null, 10m, 10m, qtyDiff, priceDiffRon, result, decision, null, null, null, null);

    /// <summary>Linie de <paramref name="qty"/> bucăți cu valoarea netă dată.</summary>
    private static SupplierInvoiceLineDto Line(decimal qty, decimal net) =>
        new(1, 1, InvoiceLineKind.Goods, 1, "V1", "Articol 1", 1, true, 1, "BUC", 1m, qty, qty, 10m, 0m, net, net, 1, "S", 21m, "A", 100m, 0m, 0m, 0m, null, null, null, null,
            null, null, null);

    [Theory]
    [InlineData(InvoiceMatchResult.WithinTolerance, null, 1)]
    [InlineData(InvoiceMatchResult.PriceDifference, MatchDecision.Accepted, 1)]
    [InlineData(InvoiceMatchResult.PriceDifference, null, 0)]
    [InlineData(InvoiceMatchResult.PriceDifference, MatchDecision.CreditNoteRequested, 0)]
    [InlineData(InvoiceMatchResult.QuantityDifference, MatchDecision.Accepted, 0)]
    public void Only_the_price_within_tolerance_or_accepted_changed_the_cost(InvoiceMatchResult result, MatchDecision? decision, decimal expected)
    {
        Assert.Equal(expected, InvoiceCorrectionRules.CostRon(Match(result, decision, priceDiffRon: 1m)));
        Assert.Equal(0m, InvoiceCorrectionRules.CostRon(Match(result, decision, priceDiffRon: 1m, receiptLineId: null)));
    }

    [Theory]
    [InlineData(4, 40)]
    [InlineData(-4, -40)]
    [InlineData(0, 0)]
    public void The_quantity_difference_is_valued_at_the_price_of_the_invoice(decimal qtyDiff, decimal expected) =>
        Assert.Equal(expected, InvoiceCorrectionRules.ExpenseRon(Line(10m, 100m), Match(InvoiceMatchResult.QuantityDifference, MatchDecision.Accepted, qtyDiff)));

    /// <summary>Suma se recalculează la întoarcere, deci e la doi zecimali, cu jumătatea în afara lui zero, oricare ar fi politica de rotunjire a firmei din ziua aceea.</summary>
    [Theory]
    [InlineData(1, 50.01)]
    [InlineData(-1, -50.01)]
    public void The_quantity_difference_is_rounded_the_same_way_when_accepted_and_when_returned(decimal qtyDiff, decimal expected) =>
        Assert.Equal(expected, InvoiceCorrectionRules.ExpenseRon(Line(2m, 100.01m), Match(InvoiceMatchResult.QuantityDifference, MatchDecision.Accepted, qtyDiff)));

    /// <summary>Corecția pe două loturi egale și întoarcerea ei se împart la fel, deci fiecare lot revine la costul lui.</summary>
    [Fact]
    public void The_cost_correction_is_split_over_the_lots_the_same_way_when_made_and_when_returned()
    {
        IReadOnlyList<ReceiptTrackingRow> tracking = [new(11, 10, 5m), new(12, 10, 5m), new(13, 20, 1m)];
        Assert.Equal([(11L, 0.03m), (12L, 0.02m)], InvoiceControlRules.Targets(tracking, 10, 0.05m).Select(t => (t.SourceLineId, t.ManualAmountRon!.Value)));
        Assert.Equal([(11L, -0.03m), (12L, -0.02m)], InvoiceControlRules.Targets(tracking, 10, -0.05m).Select(t => (t.SourceLineId, t.ManualAmountRon!.Value)));
    }

    [Theory]
    [InlineData(MatchDecision.Accepted, 10, true)]
    [InlineData(MatchDecision.CreditNoteRequested, 10, true)]
    [InlineData(MatchDecision.CorrectedByDocument, 10, false)]
    [InlineData(MatchDecision.Accepted, 4, false)]
    [InlineData(MatchDecision.Accepted, 0, false)]
    public void Only_the_line_credited_entirely_has_nothing_left_to_accept(MatchDecision decision, decimal credited, bool refused)
    {
        var error = Record.Exception(() => InvoiceCorrectionRules.EnsureNotCredited(Line(10m, 100m), decision, credited));
        Assert.Equal(refused ? "PURCH_INVOICE_NOT_EDITABLE" : null, (error as ErpException)?.Code);
    }
}
