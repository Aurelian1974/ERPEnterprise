using Erp.Sales.Application.BillingPlans;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Contracts;

namespace Erp.Sales.Tests;

/// <summary>Vanzari V5.2 fara baza: calendarul planurilor recurente, gruparea facturarii in masa si liniile de regularizare a avansului.</summary>
public sealed class InvoicingV52Tests
{
    private static readonly DateOnly D = new(2026, 12, 10);

    [Theory]
    [InlineData(1, 1, "2026-12-01", "2026-12-31", "2026-12-01")]
    [InlineData(1, 0, "2026-02-01", "2026-02-28", "2026-02-28")]
    [InlineData(2, 5, "2026-12-01", "2026-12-31", "2027-01-05")]
    [InlineData(2, 5, "2026-12-10", "2027-01-09", "2027-01-10")]
    public void The_billing_date_is_in_the_start_month_in_advance_and_after_the_period_end_in_arrears(byte mode, byte day, string start, string end, string expected)
    {
        Assert.Equal(DateOnly.Parse(expected), BillingCalendar.BillingDate(DateOnly.Parse(start), DateOnly.Parse(end), mode, day));
    }

    [Fact]
    public void Periods_follow_the_frequency_and_are_cut_at_the_plan_end()
    {
        Assert.Equal((1, 3, 12, 6), (BillingCalendar.Months(BillingFrequency.Monthly, 0), BillingCalendar.Months(BillingFrequency.Quarterly, 0),
            BillingCalendar.Months(BillingFrequency.Yearly, 0), BillingCalendar.Months(BillingFrequency.EveryNMonths, 6)));
        Assert.Equal(new DateOnly(2027, 2, 28), BillingCalendar.PeriodEnd(new DateOnly(2026, 12, 1), 3, null));
        Assert.Equal(new DateOnly(2027, 1, 15), BillingCalendar.PeriodEnd(new DateOnly(2026, 12, 1), 3, new DateOnly(2027, 1, 15)));
        Assert.Equal("Mentenanță 01.12.2026 – 31.12.2026",
            BillingCalendar.LineText("Mentenanță {perioada}", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)));
        Assert.Null(BillingCalendar.LineText("  ", D, D));
    }

    private static MassInvoicingCandidate Note(long id, DateOnly date, InvoiceGrouping grouping, int partner = 1, long? order = null, string? split = null,
        bool pod = false, bool delivered = true, string currency = "RON") =>
        new(id, $"AV{id}", date, partner, $"Client {partner}", null, currency, order, grouping, split, "RO123", 1, delivered, pod, true, 100m);

    [Fact]
    public void Notes_are_grouped_by_the_customer_grouping_and_never_across_months_or_currencies()
    {
        var notes = new[]
        {
            Note(1, new DateOnly(2026, 11, 28), InvoiceGrouping.Monthly),
            Note(2, new DateOnly(2026, 11, 30), InvoiceGrouping.Monthly),
            Note(3, new DateOnly(2026, 12, 1), InvoiceGrouping.Monthly),
            Note(4, new DateOnly(2026, 11, 29), InvoiceGrouping.Monthly, currency: "EUR"),
            Note(5, new DateOnly(2026, 12, 2), InvoiceGrouping.PerOrder, partner: 2, order: 7),
            Note(6, new DateOnly(2026, 12, 3), InvoiceGrouping.PerOrder, partner: 2, order: 7),
            Note(7, new DateOnly(2026, 12, 3), InvoiceGrouping.PerDeliveryNote, partner: 3),
            Note(8, new DateOnly(2026, 12, 4), InvoiceGrouping.PerDeliveryNote, partner: 3),
        };
        var preview = MassInvoicingPlanner.Plan(notes, new DateOnly(2026, 12, 31));
        Assert.Equal(6, preview.Proposals.Count);
        Assert.Contains(preview.Proposals, p => p.NoteIds.SequenceEqual([1L, 2L]));
        Assert.Contains(preview.Proposals, p => p.NoteIds.SequenceEqual([5L, 6L]));
        Assert.Equal(800m, preview.TotalAmount);
    }

    [Fact]
    public void A_group_is_invoiced_only_after_its_period_ends_and_unconfirmed_deliveries_wait()
    {
        var notes = new[]
        {
            Note(1, new DateOnly(2026, 12, 4), InvoiceGrouping.Monthly, split: "10,20"),
            Note(2, new DateOnly(2026, 12, 12), InvoiceGrouping.Monthly, split: "10,20"),
            Note(3, new DateOnly(2026, 12, 7), InvoiceGrouping.Weekly),
            Note(4, new DateOnly(2026, 12, 8), InvoiceGrouping.PerDeliveryNote, pod: true, delivered: false),
        };
        var preview = MassInvoicingPlanner.Plan(notes, new DateOnly(2026, 12, 10));
        var proposal = Assert.Single(preview.Proposals);
        Assert.Equal([1L], proposal.NoteIds);
        Assert.Equal(new DateOnly(2026, 12, 10), proposal.PeriodEnd);
        Assert.Equal([2L, 3L, 4L], preview.Excluded.Select(e => e.DeliveryNoteId).Order());
        Assert.Equal([10, 20], MassInvoicingPlanner.SplitDays("20; 10, 40, x"));
    }

    [Fact]
    public void A_week_spanning_two_months_is_cut_at_the_month_end()
    {
        var (bucket, end) = MassInvoicingPlanner.Bucket(Note(1, new DateOnly(2026, 12, 30), InvoiceGrouping.Weekly));
        Assert.Equal(("W20261228", new DateOnly(2026, 12, 31)), (bucket, end));
    }

    private static InvoiceAdvanceOpen Advance(decimal percent, decimal @base, decimal vat, decimal settled = 0m) =>
        new(9, "FV 10259", D, 1, 4449, "CV 4449", "RON", percent == 11m ? 2 : 1, "S", percent, 1, @base, vat, settled, @base - settled);

    private static InvoiceLineSave Positive(decimal percent, decimal net) =>
        new(1, SalesInvoiceLineSource.DeliveryNote, 1, null, 5, null, 1, 1m, 1m, null, net, 0m, percent == 11m ? 2 : 1, percent, "S", null, net,
            Math.Round(net * percent / 100m, 2), 0m, 0m, null, null, null, null, null, null);

    [Fact]
    public void Settlement_takes_the_advance_vat_when_a_rate_is_settled_fully_and_is_capped_by_the_invoice_base()
    {
        var lines = SettleAdvancesHandler.Lines([Advance(11m, 2055m, 226.05m), Advance(21m, 696m, 146.16m)], [Positive(11m, 4110m), Positive(21m, 500m)], TestPrecision.Default);
        Assert.Equal([(-2055m, -226.05m), (-500m, -105m)], lines.Select(l => (l.NetAmount, l.VatAmount)));
        Assert.All(lines, l => Assert.Equal((SalesInvoiceLineSource.AdvanceSettlement, 9L), (l.SourceKind, l.AdvanceInvoiceId!.Value)));
        Assert.Empty(SettleAdvancesHandler.Lines([Advance(11m, 2055m, 226.05m)], [Positive(21m, 500m)], TestPrecision.Default));
    }
}
