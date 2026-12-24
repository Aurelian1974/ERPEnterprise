using Erp.Purchasing.Application.Invoices;

namespace Erp.Purchasing.Tests;

/// <summary>Mesajele refuzului la stornarea notei de credit „se refacturează” (A5 4.11; R210, livrarea 2), fără bază de date.</summary>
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
}
