using System.IO.Compression;
using System.Text;
using Erp.Integrations.Domain;

namespace Erp.Integrations.Tests;

/// <summary>Antetul facturii din arhiva SPV (02.14, 4.6; I5): factura fara semnatura, nota de credit negativa, TVA in moneda documentului.</summary>
public sealed class SpvInvoiceReaderTests
{
    [Fact]
    [Trait("Criteriu", "02.14-I5-A1")]
    public void The_zip_invoice_is_read_without_the_signature()
    {
        var header = SpvInvoiceReader.Read(Zip(("semnatura_1.xml", "<Signature/>"), ("1.xml", Invoice("Invoice", "380", "EUR",
            """<cac:TaxTotal><cbc:TaxAmount currencyID="EUR">21.00</cbc:TaxAmount></cac:TaxTotal><cac:TaxTotal><cbc:TaxAmount currencyID="RON">104.50</cbc:TaxAmount></cac:TaxTotal>"""))));

        Assert.NotNull(header);
        Assert.Equal(("FA 12", new DateOnly(2026, 10, 15), "14399840", "Furnizor SRL", "18547290", "EUR"),
            (header.InvoiceNumber, header.IssueDate, header.SupplierFiscalCode, header.SupplierName, header.BuyerFiscalCode, header.CurrencyCode));
        Assert.Equal((100m, 21m, 121m, false), (header.TaxExclusiveAmount, header.VatAmount, header.TotalAmount, header.IsCreditNote));
    }

    [Fact]
    [Trait("Criteriu", "02.14-I5-A1")]
    public void A_credit_note_has_negative_values_and_an_error_archive_is_ignored()
    {
        var credit = SpvInvoiceReader.Read(Encoding.UTF8.GetBytes(Invoice("CreditNote", "381", "RON",
            """<cac:TaxTotal><cbc:TaxAmount currencyID="RON">21.00</cbc:TaxAmount></cac:TaxTotal>""")));
        Assert.Equal((-100m, -21m, -121m, true), (credit!.TaxExclusiveAmount, credit.VatAmount, credit.TotalAmount, credit.IsCreditNote));

        Assert.Null(SpvInvoiceReader.Read(Zip(("1.xml", "<header xmlns=\"mfp:anaf:dgti:efactura:mesajEroriFactuta:v1\"><Error errorMessage=\"E\"/></header>"))));
        Assert.Null(SpvInvoiceReader.Read("not xml"u8.ToArray()));
    }

    [Fact]
    [Trait("Criteriu", "SEC-05")]
    public void An_archive_that_expands_too_much_is_not_read()
    {
        var invoice = Encoding.UTF8.GetBytes(Invoice("Invoice", "380", "RON", """<cac:TaxTotal><cbc:TaxAmount currencyID="RON">21.00</cbc:TaxAmount></cac:TaxTotal>"""));
        Assert.NotNull(SpvInvoiceReader.Read(Erp.Testing.Sql.TestArchives.Declaring("1.xml", invoice, (uint)invoice.Length)));
        Assert.Null(SpvInvoiceReader.Read(Erp.Testing.Sql.TestArchives.Declaring("1.xml", invoice, 51 * 1024 * 1024)));
    }

    internal static string Invoice(string root, string type, string currency, string taxTotals, string number = "FA 12", string date = "2026-10-15",
        string supplier = "RO14399840", string buyer = "18547290") =>
        $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <{root} xmlns="urn:oasis:names:specification:ubl:schema:xsd:{root}-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2">
          <cbc:ID>{number}</cbc:ID><cbc:IssueDate>{date}</cbc:IssueDate><cbc:{root}TypeCode>{type}</cbc:{root}TypeCode><cbc:DocumentCurrencyCode>{currency}</cbc:DocumentCurrencyCode>
          <cac:AccountingSupplierParty><cac:Party><cac:PartyTaxScheme><cbc:CompanyID>{supplier}</cbc:CompanyID></cac:PartyTaxScheme><cac:PartyLegalEntity><cbc:RegistrationName>Furnizor SRL</cbc:RegistrationName></cac:PartyLegalEntity></cac:Party></cac:AccountingSupplierParty>
          <cac:AccountingCustomerParty><cac:Party><cac:PartyLegalEntity><cbc:RegistrationName>Client SRL</cbc:RegistrationName><cbc:CompanyID>{buyer}</cbc:CompanyID></cac:PartyLegalEntity></cac:Party></cac:AccountingCustomerParty>
          {taxTotals}
          <cac:LegalMonetaryTotal><cbc:TaxExclusiveAmount currencyID="{currency}">100.00</cbc:TaxExclusiveAmount><cbc:TaxInclusiveAmount currencyID="{currency}">121.00</cbc:TaxInclusiveAmount><cbc:PayableAmount currencyID="{currency}">121.00</cbc:PayableAmount></cac:LegalMonetaryTotal>
        </{root}>
        """;

    internal static byte[] Zip(params (string Name, string Content)[] entries)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(content);
            }
        }

        return buffer.ToArray();
    }
}
