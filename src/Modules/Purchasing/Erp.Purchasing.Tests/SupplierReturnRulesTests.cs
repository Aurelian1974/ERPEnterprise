using Erp.Purchasing.Application.Returns;

namespace Erp.Purchasing.Tests;

/// <summary>Cât din marfa returnată se contează ca facturată (02.04, A4 4.11; R216), fără bază de date: se returnează întâi ce nu era facturat din linia de NIR.</summary>
public sealed class SupplierReturnRulesTests
{
    private static SupplierReturnLineDto Line(long id, decimal qty, long? receiptLine) =>
        new(id, (short)id, 1, "V1", "Varianta 1", 1, "buc", 1m, qty, qty, null, null, null, null, receiptLine, receiptLine, receiptLine is null ? null : 1, null, 10m, 0m, 1, 21m,
            qty * 10m, qty * 10m, qty * 2.1m, 10m, qty * 10m, null, null, null, null);

    /// <summary>Un rând de urmărire al liniei de NIR (10 bucăți); cantitățile liniei vin la fel pe fiecare lot al ei.</summary>
    private static ReturnReceiptLine Received(long line, decimal invoiced, decimal returnedUninvoiced, short seq = 1) =>
        new(1, "NIR 1", 1, null, 1, "RON", 1m, line, 1, 1, 1m, 10m, 10m, 0m, 1, 21m, 10m, null, null, (line * 10) + seq, seq, 5m, null, null, null, null, 0m, returnedUninvoiced,
            invoiced, null, 0m, 0m);

    [Theory]
    [Trait("Criteriu", "02.04-A4-A9")]
    [InlineData(0, 0, 0, 0)]    // nimic facturat
    [InlineData(6, 0, 0, 1)]    // 4 nefacturate: 3 din prima linie și 1 din a doua
    [InlineData(6, 4, 3, 2)]    // cele 4 nefacturate s-au returnat deja
    [InlineData(6, 2, 1, 2)]    // au mai rămas 2 nefacturate
    [InlineData(4, 0, 0, 0)]    // 6 nefacturate acoperă tot returul
    [InlineData(10, 0, 3, 2)]
    [InlineData(10, 4, 3, 2)]   // facturate și cele returnate ca nefacturate
    [InlineData(12, 0, 3, 2)]   // facturat în plus
    public void The_goods_not_invoiced_go_back_first_over_the_lines_of_the_same_receipt_line(int invoiced, int returnedUninvoiced, int first, int second)
    {
        var result = SupplierReturnRules.InvoicedQuantities([Line(1, 3m, 7), Line(2, 2m, 7)], [Received(7, invoiced, returnedUninvoiced), Received(7, invoiced, returnedUninvoiced, 2)]);
        Assert.Equal((first, second), (result[1], result[2]));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A4-A9")]
    public void Each_receipt_line_is_judged_on_its_own_and_a_line_without_a_receipt_is_left_out()
    {
        var result = SupplierReturnRules.InvoicedQuantities([Line(1, 4m, 7), Line(2, 4m, 8), Line(3, 4m, null)], [Received(7, 10m, 0m), Received(8, 7m, 0m)]);
        Assert.Equal([(1L, 4m), (2L, 1m)], result.OrderBy(r => r.Key).Select(r => (r.Key, r.Value)));
    }

    /// <summary>
    /// Marfa returnată iese la valoarea cu care a intrat rândul de urmărire (aici 5 bucăți): oricum s-ar împărți pe linii și pe retururi, rândul golit scoate exact cât a intrat.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "R313")]
    public void The_goods_go_back_at_the_value_their_row_entered_with()
    {
        static SupplierReturnLineDto From(long id, decimal qty, long receiptLine) => Line(id, qty, receiptLine) with { SourceTrackingId = (receiptLine * 10) + 1 };
        static decimal[] Costs(ReturnReceiptLine row, params SupplierReturnLineDto[] lines) =>
            [.. SupplierReturnRules.Costs(lines, [row], TestPrecision.Default).OrderBy(c => c.Key).Select(c => c.Value)];

        var row = Received(7, 0m, 0m) with { EntryCostRon = 10.01m };
        Assert.Equal([10.01m], Costs(row, From(1, 5m, 7)));
        Assert.Equal([2m, 2m, 6.01m], Costs(row, From(1, 1m, 7), From(2, 1m, 7), From(3, 3m, 7)));
        Assert.Equal([6.01m], Costs(row with { EntryReturnedBase = 2m, EntryReturnedCostRon = 4m }, From(1, 3m, 7)));
        // Un ban pe rând: îl ia un singur retur, niciodată cu minus, nici după stornarea altuia.
        var cent = row with { EntryCostRon = 0.01m };
        Assert.Equal([0m, 0m, 0.01m, 0m, 0m], Costs(cent, [.. Enumerable.Range(1, 5).Select(i => From(i, 1m, 7))]));
        Assert.Equal([0m], Costs(cent with { EntryReturnedBase = 1m, EntryReturnedCostRon = 0.01m }, From(1, 1m, 7)));

        // Fără valoarea rândului (NIR dinainte de R313) sau fără NIR, costul rămâne cantitatea × costul unitar.
        Assert.Empty(Costs(Received(7, 0m, 0m), From(1, 5m, 7)));
        Assert.Empty(Costs(row, Line(1, 5m, null)));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A4-A9")]
    public void A_line_that_leaves_from_several_lots_has_one_row_with_the_summed_cost() =>
        Assert.Equal([new ReturnMovement(1, 11, 62m), new ReturnMovement(2, 13, 9m)],
            SupplierReturnRules.ByLine([new ReturnMovement(1, 11, 20m), new ReturnMovement(1, 12, 42m), new ReturnMovement(2, 13, 9m)]));
}
