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
            [new CreditNoteLine(source.SourceDocumentType, source.SourceLineId, -qty, 10m, 0m)], [invoice, fromReturn])) as ErpException;

        Assert.Equal(allowed ? null : InvoiceErrorCodes.CreditQtyExceeded, Refusal(invoice)?.Code);
        if (returned > 0)
        {
            Assert.Equal(allowed ? null : InvoiceErrorCodes.CreditQtyExceeded, Refusal(fromReturn)?.Code);
        }
    }
}
