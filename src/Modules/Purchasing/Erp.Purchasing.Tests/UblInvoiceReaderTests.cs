using System.IO.Compression;
using System.Text;
using Erp.Purchasing.Application.Invoices;

namespace Erp.Purchasing.Tests;

/// <summary>Citirea e-Facturii (A5 3.1, 4.1): antetul, referințele, liniile, nota de credit și arhiva SPV.</summary>
public sealed class UblInvoiceReaderTests
{
    public const string Sample = """
        <?xml version="1.0" encoding="UTF-8"?>
        <Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2"
                 xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"
                 xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">
          <cbc:CustomizationID>urn:cen.eu:en16931:2017#compliant#urn:efactura.mfinante.ro:CIUS-RO:1.0.1</cbc:CustomizationID>
          <cbc:ID>IC 77301</cbc:ID>
          <cbc:IssueDate>2026-11-26</cbc:IssueDate>
          <cbc:DueDate>2026-12-26</cbc:DueDate>
          <cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode>
          <cbc:DocumentCurrencyCode>RON</cbc:DocumentCurrencyCode>
          <cac:OrderReference><cbc:ID>CF 2290</cbc:ID></cac:OrderReference>
          <cac:DespatchDocumentReference><cbc:ID>IC 5530</cbc:ID></cac:DespatchDocumentReference>
          <cac:AccountingSupplierParty><cac:Party>
            <cac:PartyTaxScheme><cbc:CompanyID>RO 14399840</cbc:CompanyID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:PartyTaxScheme>
            <cac:PartyLegalEntity><cbc:RegistrationName>Izvorul Carpaților SA</cbc:RegistrationName></cac:PartyLegalEntity>
          </cac:Party></cac:AccountingSupplierParty>
          <cac:AccountingCustomerParty><cac:Party>
            <cac:PartyLegalEntity><cbc:RegistrationName>Exemplu SRL</cbc:RegistrationName><cbc:CompanyID>RO12345678</cbc:CompanyID></cac:PartyLegalEntity>
          </cac:Party></cac:AccountingCustomerParty>
          <cac:TaxTotal><cbc:TaxAmount currencyID="RON">392.45</cbc:TaxAmount></cac:TaxTotal>
          <cac:LegalMonetaryTotal>
            <cbc:LineExtensionAmount currencyID="RON">3567.72</cbc:LineExtensionAmount>
            <cbc:TaxExclusiveAmount currencyID="RON">3567.72</cbc:TaxExclusiveAmount>
            <cbc:TaxInclusiveAmount currencyID="RON">3960.17</cbc:TaxInclusiveAmount>
            <cbc:PayableAmount currencyID="RON">3960.17</cbc:PayableAmount>
          </cac:LegalMonetaryTotal>
          <cac:InvoiceLine>
            <cbc:ID>1</cbc:ID>
            <cbc:InvoicedQuantity unitCode="H87">1200</cbc:InvoicedQuantity>
            <cbc:LineExtensionAmount currencyID="RON">1452.00</cbc:LineExtensionAmount>
            <cac:Item>
              <cbc:Name>Apă plată 0,5 l PET</cbc:Name>
              <cac:SellersItemIdentification><cbc:ID>IC-0500-PET</cbc:ID></cac:SellersItemIdentification>
              <cac:ClassifiedTaxCategory><cbc:ID>S</cbc:ID><cbc:Percent>11</cbc:Percent><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:ClassifiedTaxCategory>
            </cac:Item>
            <cac:Price><cbc:PriceAmount currencyID="RON">1.21</cbc:PriceAmount></cac:Price>
          </cac:InvoiceLine>
          <cac:InvoiceLine>
            <cbc:ID>2</cbc:ID>
            <cbc:InvoicedQuantity unitCode="H87">864</cbc:InvoicedQuantity>
            <cbc:LineExtensionAmount currencyID="RON">2115.72</cbc:LineExtensionAmount>
            <cac:Item>
              <cbc:Name>Apă plată 1,5 l</cbc:Name>
              <cac:StandardItemIdentification><cbc:ID schemeID="0160">5941234000154</cbc:ID></cac:StandardItemIdentification>
              <cac:ClassifiedTaxCategory><cbc:ID>S</cbc:ID><cbc:Percent>11</cbc:Percent><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:ClassifiedTaxCategory>
            </cac:Item>
            <cac:Price><cbc:PriceAmount currencyID="RON">2.4487</cbc:PriceAmount></cac:Price>
          </cac:InvoiceLine>
        </Invoice>
        """;

    [Fact]
    public void An_invoice_is_read_with_its_references_and_lines()
    {
        var invoice = UblInvoiceReader.Parse(Sample);
        Assert.Equal(("IC 77301", new DateOnly(2026, 11, 26), "380", "RON", "14399840", "12345678"), (invoice.InvoiceNo, invoice.IssueDate, invoice.InvoiceTypeCode,
            invoice.CurrencyCode, invoice.SupplierFiscalCode, invoice.BuyerFiscalCode));
        Assert.Equal(("CF 2290", "IC 5530", 3567.72m, 392.45m, 3960.17m), (invoice.OrderReference, invoice.DespatchReference, invoice.NetAmount, invoice.VatAmount,
            invoice.TotalAmount));
        Assert.Equal(2, invoice.Lines.Count);
        Assert.Equal(("IC-0500-PET", "H87", 1200m, 1.21m, 11m), (invoice.Lines[0].SellerItemCode, invoice.Lines[0].UneceCode, invoice.Lines[0].Qty, invoice.Lines[0].UnitPrice,
            invoice.Lines[0].VatRatePct));
        Assert.Equal("5941234000154", invoice.Lines[1].Gtin);
    }

    [Fact]
    public void A_credit_note_has_negative_quantities_and_amounts()
    {
        var xml = Sample.Replace("<cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode>", "<cbc:InvoiceTypeCode>381</cbc:InvoiceTypeCode>", StringComparison.Ordinal);
        var credit = UblInvoiceReader.Parse(xml);
        Assert.True(credit.IsCreditNote);
        Assert.Equal((-1200m, -1452.00m, -3960.17m), (credit.Lines[0].Qty, credit.Lines[0].NetAmount, credit.TotalAmount));
    }

    [Fact]
    public void An_spv_archive_gives_its_index_and_skips_the_signature_and_a_plain_xml_gets_a_content_key()
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            using (var w = new StreamWriter(zip.CreateEntry("4211023456.xml").Open(), Encoding.UTF8))
            {
                w.Write(Sample);
            }

            using (var s = new StreamWriter(zip.CreateEntry("semnatura_4211023456.xml").Open(), Encoding.UTF8))
            {
                s.Write("<Signature/>");
            }
        }

        var files = UblInvoiceReader.Unpack("4211023456.zip", buffer.ToArray());
        Assert.Equal("4211023456", Assert.Single(files).IndexNo);

        var plain = UblInvoiceReader.Unpack("factura.xml", Encoding.UTF8.GetBytes(Sample));
        var again = UblInvoiceReader.Unpack("alt-nume.xml", Encoding.UTF8.GetBytes(Sample));
        Assert.StartsWith("MAN-", plain[0].IndexNo, StringComparison.Ordinal);
        Assert.Equal(plain[0].IndexNo, again[0].IndexNo);
    }

    [Fact]
    public void A_file_that_is_not_an_invoice_is_refused()
    {
        Assert.Equal("PURCH_INBOX_INVALID_XML", Assert.Throws<Erp.Core.Contracts.ErpException>(() => UblInvoiceReader.Parse("<Order/>")).Code);
        Assert.Equal("PURCH_INBOX_INVALID_XML", Assert.Throws<Erp.Core.Contracts.ErpException>(() => UblInvoiceReader.Parse("nu e xml")).Code);
    }

    [Fact]
    [Trait("Criteriu", "SEC-05")]
    public void An_archive_that_expands_too_much_or_is_damaged_is_refused_as_an_invalid_file()
    {
        var bomb = Erp.Testing.Sql.TestArchives.Declaring("4211023456.xml", Encoding.UTF8.GetBytes(Sample), 51 * 1024 * 1024);
        var error = Assert.Throws<Erp.Core.Contracts.ErpException>(() => UblInvoiceReader.Unpack("4211023456.zip", bomb));
        Assert.Equal(("PURCH_INBOX_INVALID_XML", "Arhiva dezarhivată depășește 50 MB."), (error.Code, error.Message));

        Assert.Equal("PURCH_INBOX_INVALID_XML",
            Assert.Throws<Erp.Core.Contracts.ErpException>(() => UblInvoiceReader.Unpack("x.zip", [0x50, 0x4B, 0x03, 0x04, 1, 2, 3])).Code);
    }

    [Fact]
    [Trait("Criteriu", "SEC-01")]
    public void An_invoice_with_a_dtd_is_refused()
    {
        var start = Sample.IndexOf("<Invoice", StringComparison.Ordinal);
        var xml = Sample.Insert(start, "<!DOCTYPE Invoice [<!ENTITY b 'x'>]>");
        Assert.Equal("PURCH_INBOX_INVALID_XML", Assert.Throws<Erp.Core.Contracts.ErpException>(() => UblInvoiceReader.Parse(xml)).Code);
    }

    [Fact]
    [Trait("Criteriu", "SEC-05")]
    public void A_quotation_response_workbook_that_expands_too_much_is_refused()
    {
        var bomb = Erp.Testing.Sql.TestArchives.Declaring("xl/workbook.xml", "<x/>"u8.ToArray(), 201 * 1024 * 1024);
        var error = Assert.Throws<Erp.Core.Contracts.ErpValidationException>(() => new Erp.Purchasing.Infrastructure.Quotations.RfqResponseWorkbook().Read(bomb));
        Assert.Contains("200 MB", Assert.Single(error.Errors["file"]), StringComparison.Ordinal);
    }
}
