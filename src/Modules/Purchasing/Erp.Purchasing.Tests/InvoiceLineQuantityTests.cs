using Erp.Core.Contracts;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests;

/// <summary>Cantitatea și valoarea unei linii, recunoscute în unitatea ei de măsură la salvarea din nou (A5 4.11, R219).</summary>
public sealed class InvoiceLineQuantityTests
{
    private static readonly PrecisionInfo SixDecimals = new(6, 6, 2, MidpointRounding.AwayFromZero);

    private static decimal D(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

    private static InvoiceLineDraft Draft(decimal qty, decimal price = 120_000m, decimal discount = 0m, string? sourceType = null, long? sourceLineId = null) =>
        new(InvoiceLineKind.Goods, 1, 1, 12m, qty, price, discount, 1, 21m, "A-S21", 100m, 0m, null, null, sourceType, 100, sourceLineId, null);

    /// <summary>Linia salvată: 8,333333 cutii de 12, adică 100 de bucăți, × 120.000 lei, cu valoarea dată.</summary>
    private static SupplierInvoiceLineDto Line(decimal net, int sign = 1) => new(1, 1, InvoiceLineKind.Goods, 1, "V", "Articol", 1, true, 1, "CUT", 12m, sign * 8.333333m, sign * 100m,
        120_000m, 0m, net, net, 1, "S", 21m, "A-S21", 100m, 0m, 0m, 0m, null, null, null, null, null, null, null);

    /// <summary>
    /// Linia nemodificată rămâne pe cantitatea de bază și pe valoarea ei, oricum s-ar fi socotit ele: din 100 de bucăți (1.000.000,00) sau din cele 8,333333 cutii ale
    /// furnizorului (999.999,96). La preț sau reducere schimbată rămâne numai cantitatea de bază; la cantitate schimbată, nimic.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData("8.333333", "120000", "0", "1000000.00", "100", "1000000.00")]
    [InlineData("8.333333", "120000", "0", "999999.96", "100", "999999.96")]
    [InlineData("8.3333330", "120000.0000001", "0", "999999.96", "100", "999999.96")]
    [InlineData("8.333333", "120001", "0", "1000000.00", "100", null)]
    [InlineData("8.333333", "120000", "5", "1000000.00", "100", null)]
    [InlineData("8.333332", "120000", "0", "1000000.00", "99.999984", null)]
    [InlineData("8", "120000", "0", "1000000.00", "96", null)]
    [InlineData("-8.333333", "120000", "0", "1000000.00", "-99.999996", null)]
    public void A_line_saved_again_keeps_what_was_not_changed(string qty, string price, string discount, string savedNet, string expectedBase, string? expectedNet)
    {
        var saved = InvoiceLineQuantity.Saved(Draft(D(qty), D(price), D(discount)), Line(D(savedNet)));

        Assert.Equal((D(expectedBase), expectedNet is null ? null : D(expectedNet)), (saved.QtyBase(SixDecimals), saved.KnownNetAmount));
    }

    /// <summary>
    /// Linia luată din sursă: 4 bucăți din cutia de 12 sunt 4 bucăți și 40.000,00 lei și la rotunjirea spre zero, pe factură și pe notă; cantitatea se rotunjește la
    /// zecimalele firmei, valoarea ține seama de reducere.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData("4", "0", MidpointRounding.ToZero, "4", "40000.00")]
    [InlineData("-4", "0", MidpointRounding.ToZero, "-4", "-40000.00")]
    [InlineData("4", "0", MidpointRounding.AwayFromZero, "4", "40000.00")]
    [InlineData("100", "5", MidpointRounding.AwayFromZero, "100", "950000.00")]
    [InlineData("1.23456", "0", MidpointRounding.AwayFromZero, "1.235", "12345.60")]
    public void A_line_taken_from_its_source_loses_nothing_to_the_unit_factor(string qtyBase, string discount, MidpointRounding rounding, string expectedBase, string expectedNet)
    {
        var taken = InvoiceLineQuantity.Taken(Draft(0m, discount: D(discount)), D(qtyBase), new PrecisionInfo(6, 3, 2, rounding));

        Assert.Equal((D(qtyBase) / 12m, D(expectedBase), D(expectedNet)), (taken.Qty, taken.KnownQtyBase, taken.KnownNetAmount));
    }

    /// <summary>
    /// Cantitatea schimbată a notei: cea creditabilă, cu valoarea ei, când se scrie la fel în unitatea de măsură a liniei; altfel cea scrisă, cu cantitatea de bază rotunjită la
    /// zecimalele firmei. Când rotunjirea nu mai arată cantitatea scrisă (1,5 grame = 0,002 kg; o bucată = 0,083 cutii), valoarea se socotește din cantitatea scrisă.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData("-8.333333", "12", "100", 6, "-100", "-1000000.00")]
    [InlineData("-6.666667", "12", "80", 6, "-80", "-800000.00")]
    [InlineData("-0.000333", "3000", "1", 6, "-1", "-40.00")]
    [InlineData("-8.333332", "12", "100", 6, "-99.999984", "-999999.84")]
    [InlineData("-8.333333", "12", "0", 6, "-99.999996", "-999999.96")]
    [InlineData("-8.3333", "12", "100", 6, "-99.9996", "-999996.00")]
    [InlineData("-8.3333", "12", "100", 3, "-100", null)]
    [InlineData("-7.9167", "12", "100", 3, "-95", null)]
    [InlineData("-7.916667", "12", "100", 3, "-95", "-950000.00")]
    [InlineData("-8", "12", "100", 3, "-96", "-960000.00")]
    [InlineData("-1.5", "0.001", "0.010", 3, "-0.002", null)]
    [InlineData("-2", "0.001", "0.010", 3, "-0.002", "-240000.00")]
    [InlineData("-1", "0.083333", "0.417", 3, "-0.083", null)]
    [InlineData("0", "12", "0", 6, "0", null)]
    public void A_changed_note_quantity_is_the_creditable_one_or_stays_as_written(string qty, string factor, string creditable, byte decimals, string expectedBase, string? expectedNet)
    {
        var precision = SixDecimals with { QuantityDecimals = decimals };
        var line = InvoiceLineQuantity.Credited(Draft(D(qty)) with { UomFactor = D(factor) }, D(creditable), null, precision);

        Assert.Equal((D(qty), D(expectedBase), expectedNet is null ? null : D(expectedNet)), (PrecisionRounding.Stored(line.Qty), line.QtyBase(precision), line.KnownNetAmount));
        // Prețul schimbat și scris la loc dă aceeași valoare: linia salvată are cantitatea și cantitatea de bază de mai sus.
        var again = InvoiceLineQuantity.Credited(line with { Qty = D(qty), KnownQtyBase = line.QtyBase(precision), KnownNetAmount = null }, D(creditable), null, precision);
        Assert.Equal((line.QtyBase(precision), line.KnownNetAmount), (again.QtyBase(precision), again.KnownNetAmount));
    }

    /// <summary>
    /// Nota ia tot ce mai poate credita din linia sursă: linia întreagă la „se refacturează”; restul facturat în plus la linia din NIR; restul necreditat la linia fără NIR;
    /// marfa returnată încă necreditată la retur, cel mult restul liniei lui, cu sau fără NIR; limita comună la marfa facturată înaintea recepției. Când două se scriu la fel în
    /// cutii (100 și 99,999996), o ia pe cea mai mică, pe care o trece și verificarea notei. Linia altei surse și linia fără sursă rămân cum sunt.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(PurchaseDocumentTypes.SupplierInvoice, 1, CreditNoteReason.ToBeReinvoiced, "-8.333333", "-100")]
    [InlineData(PurchaseDocumentTypes.SupplierInvoice, 1, CreditNoteReason.OverInvoiced, "-8.333333", "-99.999996")]
    [InlineData(PurchaseDocumentTypes.SupplierInvoice, 1, CreditNoteReason.OverInvoiced, "-1.666667", "-20")]
    [InlineData(PurchaseDocumentTypes.SupplierInvoice, 1, CreditNoteReason.OverInvoiced, "-7.916667", "-95.000004")]
    [InlineData(PurchaseDocumentTypes.SupplierInvoice, 2, null, "-7.916667", "-95")]
    [InlineData(PurchaseDocumentTypes.SupplierInvoice, 3, null, "-4.166667", "-50")]
    [InlineData(PurchaseDocumentTypes.SupplierInvoice, 9, null, "-8.333333", "-99.999996")]
    [InlineData(PurchaseDocumentTypes.SupplierReturn, 11, null, "-6.666667", "-80.000004")]
    [InlineData(PurchaseDocumentTypes.SupplierReturn, 11, null, "-4.166667", "-50")]
    [InlineData(PurchaseDocumentTypes.SupplierReturn, 11, null, "-2.916667", "-35.000004")]
    [InlineData(PurchaseDocumentTypes.SupplierReturn, 13, null, "-4.166667", "-50")]
    [InlineData(PurchaseDocumentTypes.SupplierReturn, 1, null, "-6.666667", "-80.000004")]
    [InlineData(PurchaseDocumentTypes.SupplierReturn, 12, null, "-6.666667", "-80")]
    [InlineData(PurchaseDocumentTypes.SupplierReturn, 14, null, "-8.333333", "-99.999996")]
    [InlineData(PurchaseDocumentTypes.SupplierReturn, 16, null, "-6.666667", "-80")]
    [InlineData(PurchaseDocumentTypes.SupplierReturn, 15, null, "-8.333333", "-99.999996")]
    [InlineData(PurchaseDocumentTypes.SupplierInvoice, 4, null, "-8.333333", "-99.999996")]
    [InlineData(null, null, null, "-8.333333", "-99.999996")]
    public void A_credit_note_line_takes_the_whole_quantity_it_can_credit(string? sourceType, int? sourceLineId, CreditNoteReason? reason, string qty, string expected)
    {
        static CreditSourceQty Invoice(long id, long? receiptLine, decimal linked, decimal credited, decimal receivedAfter = 0m, decimal returned = 0m) =>
            new(PurchaseDocumentTypes.SupplierInvoice, id, 100, "FF-1", (byte)SupplierInvoiceStatus.Validated, 1, 100m, receiptLine, 0m, linked, credited, returned, 0m, 0m,
                receivedAfter, 120_000m, 0m, null, 0m, null);
        static CreditSourceQty Return(long id, decimal qtyBase, decimal credited, decimal quota, long? invoiceLine = null, long? receiptLine = 51) =>
            new(PurchaseDocumentTypes.SupplierReturn, id, 200, "RT-1", 3, 1, qtyBase, receiptLine, 240m, 240m, credited, 180m, 0m, 0m, 0m, 120_000m, 0m, invoiceLine, 0m, null, quota);
        CreditSourceQty[] context =
        [
            Invoice(1, 50, linked: 75m, credited: 5m),
            Invoice(2, null, linked: 0m, credited: 5m),
            // Facturată înaintea mărfii: 100 − 95 recepționat + 45 returnat = 50.
            Invoice(3, null, linked: 0m, credited: 0m, receivedAfter: 95m, returned: 45m),
            // Din linia de NIR se pot credita 180 cu totul, s-au creditat 130 din toate retururile ei.
            Return(11, 80m, credited: 130m, quota: 180m),
            // Două retururi de 100 din aceeași linie de NIR, cu 20 creditate din acesta: linia de NIR mai are 180, dar returul numai 80.
            Return(12, 100m, credited: 20m, quota: 200m),
            Return(13, 60m, credited: 0m, quota: 95m, invoiceLine: 3),
            // Facturat 99,999996 din cele 100 returnate; la linia 4, facturată înaintea mărfii, returul a fost de 99,999996.
            Return(14, 100m, credited: 0m, quota: 99.999996m),
            Invoice(4, null, linked: 0m, credited: 0m, receivedAfter: 100m, returned: 99.999996m),
            Return(15, 100m, credited: 0m, quota: 100m, invoiceLine: 4),
            // Retur fără NIR: numai restul liniei lui.
            Return(16, 120m, credited: 0m, quota: 0m, receiptLine: null),
        ];
        var uncredited = context.ToDictionary(c => (c.SourceDocumentType, c.SourceLineId), c => c.QtyBase);
        uncredited[(PurchaseDocumentTypes.SupplierInvoice, 1)] = 95m;
        uncredited[(PurchaseDocumentTypes.SupplierInvoice, 2)] = 95m;
        uncredited[(PurchaseDocumentTypes.SupplierReturn, 12)] = 80m;
        uncredited[(PurchaseDocumentTypes.SupplierReturn, 16)] = 80m;

        Assert.Equal(D(expected),
            CreditNoteRules.WithExactQty(Draft(D(qty), sourceType: sourceType, sourceLineId: sourceLineId), reason, context, uncredited, null, SixDecimals).QtyBase(SixDecimals));
    }

    /// <summary>
    /// Nota pe toată linia, la prețul facturii, are chiar valoarea facturii, cu minus, și când furnizorul a socotit-o din cantitatea scrisă; la alt preț, la o parte din linie
    /// sau fără linia facturii, valoarea se socotește. La preț schimbat rămâne cantitatea de bază salvată, iar linia nemodificată rămâne cu totul.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public void A_note_on_the_whole_invoice_line_has_the_value_of_the_invoice()
    {
        var invoiceLine = Line(999_999.96m);
        CreditSourceQty[] context = [new(PurchaseDocumentTypes.SupplierInvoice, 1, 100, "FF-1", (byte)SupplierInvoiceStatus.Validated, 1, 100m, null, 0m, 0m, 0m, 0m, 0m, 0m, 0m,
            120_000m, 0m, null, 0m, null)];
        var uncredited = new Dictionary<(string, long), decimal> { [(PurchaseDocumentTypes.SupplierInvoice, 1)] = 100m };
        (decimal?, decimal?) Note(InvoiceLineDraft draft, SupplierInvoiceLineDto? line)
        {
            var note = CreditNoteRules.WithExactQty(draft with { SourceDocumentType = PurchaseDocumentTypes.SupplierInvoice, SourceLineId = 1 }, null, context, uncredited, line, SixDecimals);
            return (note.KnownQtyBase, note.KnownNetAmount);
        }

        Assert.Equal((-100m, -999_999.96m), Note(Draft(-8.333333m), invoiceLine));
        Assert.Equal((-100m, -991_666.67m), Note(Draft(-8.333333m, price: 119_000m), invoiceLine));
        Assert.Equal((-100m, -1_000_000m), Note(Draft(-8.333333m), null));
        Assert.Equal((-96m, -960_000m), Note(Draft(-8m), invoiceLine));
        Assert.Equal((-100m, -999_999.96m), Note(Draft(-8.333333m) with { KnownQtyBase = -100m }, invoiceLine));
        Assert.Equal((-100m, -991_666.67m), Note(Draft(-8.333333m, price: 119_000m) with { KnownQtyBase = -100m }, invoiceLine));
        Assert.Equal((-99.999996m, -999_999.96m), Note(Draft(-8.333333m) with { KnownQtyBase = -99.999996m }, invoiceLine));
        Assert.Equal((-96m, -952_000m), Note(Draft(-8m, price: 119_000m) with { KnownQtyBase = -96m }, invoiceLine));
        Assert.Equal((-100m, -1_000_000m), Note(Draft(-8.333333m) with { KnownQtyBase = -100m, KnownNetAmount = -1_000_000m }, invoiceLine));

        // 5 bucăți dintr-o cutie de 12 (factor 0,083333) sunt 0,417 cutii la 3 zecimale, adică 5,00402 bucăți: linia întreagă se recunoaște după cantitatea facturii.
        var pieces = invoiceLine with { UomFactor = 0.083333m, Qty = 5m, QtyBase = 0.417m, UnitPrice = 120m, NetAmount = 600m };
        var draft = Draft(-5m, price: 120m) with { UomFactor = 0.083333m };
        var threeDecimals = SixDecimals with { QuantityDecimals = 3 };
        InvoiceLineDraft Pieces(InvoiceLineDraft line) => InvoiceLineQuantity.Credited(line, 0.417m, pieces, threeDecimals);
        Assert.Equal((-5m, -0.417m, -600m), (Pieces(draft).Qty, Pieces(draft).KnownQtyBase, Pieces(draft).KnownNetAmount));
        Assert.Equal((-5m, -0.417m, null), (Pieces(draft with { UnitPrice = 130m }).Qty, Pieces(draft with { UnitPrice = 130m }).KnownQtyBase, Pieces(draft with { UnitPrice = 130m }).KnownNetAmount));
        Assert.Equal((true, false), (InvoiceLineQuantity.IsWhole(draft, pieces), InvoiceLineQuantity.IsWhole(draft with { Qty = -4.9999m }, pieces)));
    }
}
