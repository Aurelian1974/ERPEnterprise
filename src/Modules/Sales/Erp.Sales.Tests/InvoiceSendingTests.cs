using System.Text;
using System.Xml.Linq;
using Erp.Pdf;
using Erp.Sales.Application.EInvoices;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Contracts;
using Erp.Sales.Infrastructure.Invoices;

namespace Erp.Sales.Tests;

/// <summary>Vanzari V5.6: PDF-ul facturii si PDF-ul atasat in UBL (EInvoiceAttachPdf, AdditionalDocumentReference).</summary>
public sealed class InvoiceSendingTests
{
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    private static EInvoiceSource Parties(byte partnerType = 1) =>
        new(new EInvoiceHeaderRow(1, SalesInvoiceKind.Standard, "FV 10247", new DateOnly(2026, 12, 1), null, new DateOnly(2026, 12, 31), "RON", 1m, 231m,
                null, "PO-1", "C-12", null, null, null, null, "30", "RO49AAAA1B31007593840000", SalesInvoiceStatus.Validated, SalesEInvoiceStatus.ToSend, 9, [1]),
            new EInvoiceSellerRow("Exemplu Distributie SRL", "123456", true, "J40/1234/2015", "Str. Exemplu 1", "Cluj-Napoca", "400001", "CJ", "RO"),
            new EInvoiceBuyerRow("Market SRL", "654321", true, partnerType, "Str. Exemplu 3", "Cluj-Napoca", null, "CJ", "RO", "facturi@market.ro", null),
            [new EInvoiceLineRow(1, "Apă minerală 0,5 l", "APA05", null, "H87", 100m, 11m, 1100m, "S", 21m)],
            [new EInvoiceVatRow("S", 21m, 1100m, 231m, null, null)], []);

    private static SalesInvoiceDetail Invoice(SalesInvoiceStatus status, string? number, string currency = "RON") =>
        new(new SalesInvoiceHeaderDto(1, number, new DateOnly(2026, 12, 1), new DateOnly(2026, 11, 28), 1, "FV-MAN", "INVOICE", SalesInvoiceKind.Standard, 9,
                "Market SRL", "654321", null, null, null, null, currency, currency == "RON" ? 1m : 5.0912m, currency == "RON" ? null : new DateOnly(2026, 11, 30),
                true, null, 30, null, new DateOnly(2026, 12, 31), "PO-1", "C-12", null, null, null, null, 1100m, 231m, 1331m, 0m, 1331m, 1100m, 231m, 1331m, 0m,
                SalesEInvoiceStatus.ToSend, null, status, "Mulțumim!", "Taxare inversă conform art. 331", DateTime.UtcNow, "Ana", null, [1],
                BillingPeriodFrom: new DateOnly(2026, 11, 1), BillingPeriodTo: new DateOnly(2026, 11, 30)),
            [new SalesInvoiceLineDto(1, 1, SalesInvoiceLineSource.Manual, null, null, null, null, null, null, 5, "APA05", "Apă minerală 0,5 l — ăâîșț", true, 1,
                "BUC", 100m, 100m, 11m, 11m, 5m, 1, 21m, "S", null, null, 1100m, 231m, 1100m, 231m, "C-9", null, null, null, null, null, null)],
            [new SalesInvoiceVatDto("S", 21m, 1100m, 231m, 1100m, 231m, null, null)],
            [new SalesInvoiceDueDto(1, new DateOnly(2026, 12, 15), 665.5m), new SalesInvoiceDueDto(2, new DateOnly(2026, 12, 31), 665.5m)]);

    [Fact]
    public void The_invoice_pdf_is_generated_for_a_validated_invoice_a_draft_and_a_foreign_currency_invoice()
    {
        PdfSetup.Configure("Community");
        var printer = new InvoicePrinter();
        foreach (var invoice in new[] { Invoice(SalesInvoiceStatus.Validated, "FV 10247"), Invoice(SalesInvoiceStatus.Draft, null),
            Invoice(SalesInvoiceStatus.Validated, "FV 10248", "EUR") })
        {
            var pdf = printer.Print(invoice, Parties(partnerType: 4));
            Assert.True(pdf.Length > 1000);
            Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        }

        Assert.Equal("Factura FV-10247.pdf", InvoiceFiles.PdfName("FV/10247"));
        Assert.Equal("Factura ciorna.pdf", InvoiceFiles.PdfName(null));
    }

    [Fact]
    public void With_einvoice_attach_pdf_the_ubl_carries_the_pdf_as_an_additional_document_after_the_contract()
    {
        var (document, errors) = EInvoiceDocuments.Build(1, Parties());
        Assert.Empty(errors);
        var plain = XDocument.Parse(UblInvoiceWriter.Write(document)).Root!;
        Assert.Null(plain.Element(Cac + "AdditionalDocumentReference"));

        var bytes = Encoding.ASCII.GetBytes("%PDF-1.7 test");
        var root = XDocument.Parse(UblInvoiceWriter.Write(document with { Pdf = new EInvoiceAttachmentDto("Factura FV 10247.pdf", "application/pdf", bytes) })).Root!;
        var reference = root.Element(Cac + "AdditionalDocumentReference")!;
        Assert.Equal("FV 10247", reference.Element(Cbc + "ID")!.Value);
        var binary = reference.Element(Cac + "Attachment")!.Element(Cbc + "EmbeddedDocumentBinaryObject")!;
        Assert.Equal(("application/pdf", "Factura FV 10247.pdf"), (binary.Attribute("mimeCode")!.Value, binary.Attribute("filename")!.Value));
        Assert.Equal(bytes, Convert.FromBase64String(binary.Value));

        // Ordinea UBL: dupa ContractDocumentReference, inaintea furnizorului (validarea XSD a ANAF).
        var names = root.Elements().Select(e => e.Name.LocalName).ToList();
        Assert.True(names.IndexOf("ContractDocumentReference") < names.IndexOf("AdditionalDocumentReference"));
        Assert.True(names.IndexOf("AdditionalDocumentReference") < names.IndexOf("AccountingSupplierParty"));
    }
}
