using Erp.Core.Contracts;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests;

/// <summary>Mesajele refuzului la stornarea notei de credit „se refacturează” și limita comună a mărfii facturate înaintea recepției (A5 4.11; R210), fără bază de date.</summary>
public sealed class CreditNoteRulesTests
{
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public void The_refusal_names_a_draft_invoice_without_a_supplier_number_by_its_date_and_author()
    {
        var error = CreditNoteRules.ReceiptReinvoiced([new ReceiptLineInvoice(7, null, " ", new DateOnly(2026, 12, 24), SupplierInvoiceStatus.Draft, "Ana Pop")]);
        Assert.Equal(InvoiceErrorCodes.CreditReceiptReinvoiced, error.Code);
        Assert.Contains("24.12.2026", error.Message, StringComparison.Ordinal);
        Assert.Contains("Ana Pop", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public void The_refusal_names_the_validated_invoice_by_its_numbers_and_says_when_no_invoice_holds_the_receipt()
    {
        var held = CreditNoteRules.ReceiptReinvoiced([new ReceiptLineInvoice(7, "FF-2026-000009", "IC 77", new DateOnly(2026, 12, 24), SupplierInvoiceStatus.Validated, null)]);
        Assert.Contains("IC 77 (FF-2026-000009)", held.Message, StringComparison.Ordinal);

        // NIR-ul stornat sau cu linia închisă: nicio factură nu îl ține, deci mesajul nu trimite la una.
        var free = CreditNoteRules.ReceiptReinvoiced([]);
        Assert.Equal(InvoiceErrorCodes.CreditReceiptReinvoiced, free.Code);
        Assert.DoesNotContain("refacturat", free.Message, StringComparison.Ordinal);
        Assert.Contains("stornat", free.Message, StringComparison.Ordinal);
    }

    private static readonly CreditSourceQty AssetLine = new(PurchaseDocumentTypes.SupplierInvoice, 1, 100, "FF-1", (byte)SupplierInvoiceStatus.Validated, 1, 2m, null, 0m, 0m,
        0m, 0m, 0m, 0m, 0m, 500m, 10m, null, 0m, null, NonStockAssetKind: 2, ProjectId: 9);

    public static TheoryData<string, CreditSourceQty, CreditNoteLine, string?> AssetLines
    {
        get
        {
            var note = new CreditNoteLine(PurchaseDocumentTypes.SupplierInvoice, 1, -1m, 500m, 10m, 2);
            return new()
            {
                { "o bucată, la prețul facturii", AssetLine, note, null },
                { "o parte de bucată din mijlocul fix", AssetLine with { NonStockAssetKind = 1 }, note with { NonStockAssetKind = 1, QtyBase = -0.5m }, InvoiceErrorCodes.CreditWholeLine },
                { "toată linia de mijloc fix facturată cu zecimale", AssetLine with { NonStockAssetKind = 1, QtyBase = 1.5m }, note with { NonStockAssetKind = 1, QtyBase = -1.5m }, null },
                { "o parte din investiția în curs", AssetLine, note with { QtyBase = -0.5m }, null },
                { "alt preț", AssetLine, note with { UnitPrice = 400m }, InvoiceErrorCodes.CreditWholeLine },
                { "altă reducere", AssetLine, note with { DiscountPct = 0m }, InvoiceErrorCodes.CreditWholeLine },
                { "linia are deja o reducere de preț", AssetLine with { RebateAmount = 50m }, note, InvoiceErrorCodes.CreditWholeLine },
                { "linia a trecut pe cheltuială", AssetLine with { NonStockAssetKind = 0 }, note, InvoiceErrorCodes.CreditAssetLine },
                { "linia a devenit de imobilizare", AssetLine, note with { NonStockAssetKind = 0 }, InvoiceErrorCodes.CreditAssetLine },
                { "mijloc fix luat din NIR", AssetLine with { ReceiptLineId = 50 }, note, InvoiceErrorCodes.CreditAssetLine },
            };
        }
    }

    /// <summary>Linia de imobilizare (R214): bucăți întregi, la prețul și reducerea facturii, cât linia are același fel și nu vine din NIR.</summary>
    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [MemberData(nameof(AssetLines))]
    public void An_asset_line_is_credited_by_pieces_at_the_price_of_the_invoice(string scenario, CreditSourceQty source, CreditNoteLine note, string? code)
    {
        Assert.NotEmpty(scenario);
        Assert.Equal(code, (Record.Exception(() => CreditNoteRules.Check(null, [note], [source])) as ErpException)?.Code);
    }

    /// <summary>Linia notei ia felul, centrul, proiectul și TVA-ul liniei de factură; pe o linie obișnuită felul e 0, iar restul rămâne al ei.</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public void The_note_line_takes_the_asset_kind_the_project_and_the_vat_of_the_invoice_line()
    {
        var source = AssetLine with { CostCenterId = 8, VatRateId = 3, VatPercent = 11m, VatOperationType = "A-S11", DeductiblePct = 50m };
        var draft = new InvoiceLineDraft(InvoiceLineKind.Service, 1, 1, 1m, -1m, 500m, 10m, 1, 21m, "N", 100m, 0m, null, 5, PurchaseDocumentTypes.SupplierInvoice, 100, 1, null);
        Assert.Equal(draft with { NonStockAssetKind = 2, CostCenterId = 8, ProjectId = 9, VatRateId = 3, VatPercent = 11m, VatOperationType = "A-S11", DeductiblePct = 50m },
            CreditNoteRules.WithAssetLine(draft, [source]));
        Assert.Equal(draft, CreditNoteRules.WithAssetLine(draft with { NonStockAssetKind = 1 }, [source with { NonStockAssetKind = 0 }]));
        var fromReturn = draft with { SourceDocumentType = PurchaseDocumentTypes.SupplierReturn };
        Assert.Equal(fromReturn, CreditNoteRules.WithAssetLine(fromReturn, [source]));
    }

    /// <summary>
    /// Linia de factură 10, recepționată după ea pe două linii de NIR (6 și 4): limita e pe linia facturii, facturat − recepționat + returnat − creditat din
    /// factură − creditat din retur, iar fără marfă returnată nota din factură nu are limită nouă.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(10, 0, 0, 0, 4, true)]
    [InlineData(10, 4, 0, 0, 4, true)]
    [InlineData(10, 4, 0, 0, 5, false)]
    [InlineData(10, 4, 0, 4, 1, false)]
    [InlineData(10, 6, 4, 0, 2, true)]
    [InlineData(10, 6, 4, 0, 3, false)]
    [InlineData(6, 2, 4, 0, 2, true)]
    [InlineData(6, 2, 4, 0, 3, false)]
    public void Goods_invoiced_before_the_receipt_have_one_limit_for_both_notes(int received, int returned, int creditedFromInvoice, int creditedFromReturn, int qty, bool allowed)
    {
        var invoice = new CreditSourceQty(PurchaseDocumentTypes.SupplierInvoice, 1, 100, "FF-1", (byte)SupplierInvoiceStatus.Validated, 1, 10m, null, 0m, 0m, creditedFromInvoice,
            returned, 0m, 0m, received, 10m, 0m, null, creditedFromReturn, returned > 0 ? "RT-1" : null);
        // Linia de retur, pe una din liniile de NIR făcute din factură: singură ar lăsa toată cantitatea notei.
        var fromReturn = new CreditSourceQty(PurchaseDocumentTypes.SupplierReturn, 2, 200, "RT-1", 3, 1, qty, 50, 6m, 6m, 0m, 6m, 0m, 0m, 0m, 10m, 0m, 1, 0m, null, 6m);

        ErpException? Refusal(CreditSourceQty source) => Record.Exception(() => CreditNoteRules.Check(null,
            [new CreditNoteLine(source.SourceDocumentType, source.SourceLineId, -qty, 10m, 0m, 0)], [invoice, fromReturn])) as ErpException;

        Assert.Equal(allowed ? null : InvoiceErrorCodes.CreditQtyExceeded, Refusal(invoice)?.Code);
        if (returned > 0)
        {
            Assert.Equal(allowed ? null : InvoiceErrorCodes.CreditQtyExceeded, Refusal(fromReturn)?.Code);
        }
    }

    /// <summary>
    /// Două linii ale facturii din aceeași linie de NIR, cu 10 bucăți rămase de facturat: potrivirea compară fiecare linie cu toate cele 10, deci numai suma lor spune
    /// dacă s-a facturat în plus. A treia linie, din alt NIR (5 din 5, preț greșit), nu intră în sumă.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(6, 4, false)]
    [InlineData(6, 3, false)]
    [InlineData(8, 8, true)]
    [InlineData(14, 0, true)]
    public void Goods_are_invoiced_in_excess_when_all_the_lines_of_the_receipt_line_exceed_it(int first, int second, bool excess)
    {
        static SupplierInvoiceLineDto Line(long id, decimal qty) => new(id, (short)id, InvoiceLineKind.Goods, 1, "V", "Articol", 1, true, 1, "BUC", 1m, qty, qty, 12m, 0m, qty * 12m,
            qty * 12m, 1, "S", 21m, "A", 100m, 0m, 0m, 0m, null, null, null, null, null, null, null);
        static InvoiceMatchDto Match(long lineId, long receiptLineId, decimal qtyDiff, InvoiceMatchResult result) =>
            new(lineId, lineId, null, receiptLineId, 0m, null, 10m, 12m, qtyDiff, 0m, result, MatchDecision.CreditNoteRequested, null, null, null, null);
        SupplierInvoiceLineDto[] lines = [Line(1, first), Line(2, second), Line(3, 5m)];
        InvoiceMatchDto[] matches = [Match(1, 7, first - 10m, InvoiceMatchResult.QuantityDifference), Match(2, 7, second - 10m, InvoiceMatchResult.QuantityDifference),
            Match(3, 8, 0m, InvoiceMatchResult.PriceDifference)];

        Assert.Equal([excess, excess, false], matches.Select(m => CreditNoteRules.OverInvoiced(lines, matches, m)));
    }
}
