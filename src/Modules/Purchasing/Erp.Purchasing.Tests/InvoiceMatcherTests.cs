using Erp.Purchasing.Application.Invoices;

namespace Erp.Purchasing.Tests;

/// <summary>Potrivirea comandă–NIR–factură (02.04, A5 4.4): toleranțele de preț și cantitate, „fără recepție”, „fără comandă”, starea antetului.</summary>
public sealed class InvoiceMatcherTests
{
    private static MatchInput Line(decimal qty, decimal invoicePrice, decimal receiptPrice, decimal open, InvoiceLineKind kind = InvoiceLineKind.Goods) =>
        new(1, kind, "Purchasing.GoodsReceipt", qty, invoicePrice, 1m, receiptPrice, open, null, 10, null);

    [Theory]
    [Trait("Criteriu", "02.04-A5-A4")]
    // 0,4% din 2.000 lei = 8,00 lei: sub ambele praguri (0,5% = 10,00 lei, suma 10,00 lei) — trece.
    [InlineData(100, 20.08, 20, InvoiceMatchResult.WithinTolerance)]
    // 0,4% din 3.000 lei = 12,00 lei: sub procent (15,00 lei), dar peste suma fixă de 10,00 lei — minimul se aplică, nu trece.
    [InlineData(100, 30.12, 30, InvoiceMatchResult.PriceDifference)]
    [InlineData(100, 20, 20, InvoiceMatchResult.Ok)]
    public void The_price_tolerance_is_the_smaller_of_percent_and_amount(decimal qty, decimal invoicePrice, decimal receiptPrice, InvoiceMatchResult expected)
    {
        var outcome = InvoiceMatcher.Match(Line(qty, invoicePrice, receiptPrice, qty), 0m, 0.5m, 10m, TestPrecision.Default);
        Assert.Equal(expected, outcome.Result);
    }

    [Fact]
    public void FA_9921_shows_a_quantity_difference_on_FOLIE23_and_a_price_difference_on_BANDA48()
    {
        // 200 role facturate, 196 recepționate (A5 4.4, exemplul FA 9921).
        var folie = InvoiceMatcher.Match(Line(200, 38.5m, 38.5m, 196), 0m, 0.5m, 10m, TestPrecision.Default);
        Assert.Equal((InvoiceMatchResult.QuantityDifference, 4m), (folie.Result, folie.QtyDiff));
        // 948 buc la 4,15 în loc de 4,10: 47,40 lei, 1,22% — peste 0,5% și peste 10,00 lei.
        var banda = InvoiceMatcher.Match(Line(948, 4.15m, 4.10m, 948), 0m, 0.5m, 10m, TestPrecision.Default);
        Assert.Equal((InvoiceMatchResult.PriceDifference, 47.40m), (banda.Result, banda.PriceDiffAmountRon));
    }

    [Fact]
    public void Goods_without_receipt_are_not_received_from_an_order_and_without_order_otherwise_and_services_always_match()
    {
        Assert.Equal(InvoiceMatchResult.NotReceived, InvoiceMatcher.Match(new MatchInput(1, InvoiceLineKind.Goods, "Purchasing.PurchaseOrder", 5, 10, 1, null, null, 10, null, 7), 0, 0.5m, 10, TestPrecision.Default).Result);
        Assert.Equal(InvoiceMatchResult.NoOrder, InvoiceMatcher.Match(new MatchInput(1, InvoiceLineKind.Goods, null, 5, 10, 1, null, null, null, null, null), 0, 0.5m, 10, TestPrecision.Default).Result);
        Assert.Equal(InvoiceMatchResult.Ok, InvoiceMatcher.Match(new MatchInput(1, InvoiceLineKind.Service, null, 1, 500, 1, null, null, null, null, null), 0, 0.5m, 10, TestPrecision.Default).Result);
    }

    [Fact]
    public void The_header_status_follows_the_undecided_differences()
    {
        Assert.Equal(InvoiceMatchStatus.Undecided, InvoiceMatcher.Status([(InvoiceMatchResult.Ok, null), (InvoiceMatchResult.PriceDifference, null)]));
        Assert.Equal(InvoiceMatchStatus.Decided, InvoiceMatcher.Status([(InvoiceMatchResult.Ok, null), (InvoiceMatchResult.PriceDifference, MatchDecision.Accepted)]));
        Assert.Equal(InvoiceMatchStatus.WithinTolerance, InvoiceMatcher.Status([(InvoiceMatchResult.WithinTolerance, null)]));
        Assert.Equal(InvoiceMatchStatus.Matched, InvoiceMatcher.Status([(InvoiceMatchResult.Ok, null), (InvoiceMatchResult.NotReceived, null)]));
        Assert.Equal(InvoiceMatchStatus.NoSources, InvoiceMatcher.Status([(InvoiceMatchResult.NoOrder, null)]));
    }
}
