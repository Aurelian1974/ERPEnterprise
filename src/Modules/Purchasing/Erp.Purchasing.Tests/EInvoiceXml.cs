using System.Globalization;
using System.Text;

namespace Erp.Purchasing.Tests;

/// <summary>O linie de e-Factura: codul (gol: linie numai cu denumire) și denumirea furnizorului, cantitatea și prețul net, categoria de TVA (UBL) și procentul ei.</summary>
internal sealed record EInvoiceXmlLine(string? Code, string Name, decimal Qty, decimal Price, decimal VatPct, string Category = "S")
{
    /// <summary>Unitatea de măsură, cod UN/ECE.</summary>
    public string Unit { get; init; } = "H87";

    public decimal Net => decimal.Round(Qty * Price, 2, MidpointRounding.AwayFromZero);
}

/// <summary>E-Facturile testelor: UBL CIUS-RO cu totalurile calculate pe categorie și cotă, ca la furnizor, și cu motivul scutirii în totalul categoriei lui.</summary>
internal static class EInvoiceXml
{
    public static string Invoice(string number, string fiscalCode, DateOnly date, IReadOnlyList<EInvoiceXmlLine> lines, string? reasonCode = null, string? reason = null,
        string? order = null, string typeCode = "380", string? despatch = null)
    {
        var body = new StringBuilder();
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            var code = l.Code is null ? string.Empty : $"<cac:SellersItemIdentification><cbc:ID>{l.Code}</cbc:ID></cac:SellersItemIdentification>";
            body.Append(CultureInfo.InvariantCulture, $"""
                <cac:InvoiceLine><cbc:ID>{i + 1}</cbc:ID><cbc:InvoicedQuantity unitCode="{l.Unit}">{Number(l.Qty)}</cbc:InvoicedQuantity>
                <cbc:LineExtensionAmount currencyID="RON">{Money(l.Net)}</cbc:LineExtensionAmount>
                <cac:Item><cbc:Name>{l.Name}</cbc:Name>{code}
                <cac:ClassifiedTaxCategory><cbc:ID>{l.Category}</cbc:ID><cbc:Percent>{Number(l.VatPct)}</cbc:Percent><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:ClassifiedTaxCategory></cac:Item>
                <cac:Price><cbc:PriceAmount currencyID="RON">{Number(l.Price)}</cbc:PriceAmount></cac:Price></cac:InvoiceLine>
                """);
        }

        var totals = lines.GroupBy(l => (l.Category, l.VatPct)).Select(g => (g.Key.Category, g.Key.VatPct, Net: g.Sum(l => l.Net),
            Vat: decimal.Round(g.Sum(l => l.Net) * g.Key.VatPct / 100m, 2, MidpointRounding.AwayFromZero))).ToList();
        var subtotals = string.Concat(totals.Select(t => $"""
            <cac:TaxSubtotal><cbc:TaxableAmount currencyID="RON">{Money(t.Net)}</cbc:TaxableAmount><cbc:TaxAmount currencyID="RON">{Money(t.Vat)}</cbc:TaxAmount>
            <cac:TaxCategory><cbc:ID>{t.Category}</cbc:ID><cbc:Percent>{Number(t.VatPct)}</cbc:Percent>{Reason(t.Category)}<cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal>
            """));
        var (net, vat) = (totals.Sum(t => t.Net), totals.Sum(t => t.Vat));
        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"
                     xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">
              <cbc:ID>{number}</cbc:ID><cbc:IssueDate>{date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}</cbc:IssueDate><cbc:InvoiceTypeCode>{typeCode}</cbc:InvoiceTypeCode><cbc:DocumentCurrencyCode>RON</cbc:DocumentCurrencyCode>
              {(order is null ? string.Empty : $"<cac:OrderReference><cbc:ID>{order}</cbc:ID></cac:OrderReference>")}
              {(despatch is null ? string.Empty : $"<cac:DespatchDocumentReference><cbc:ID>{despatch}</cbc:ID></cac:DespatchDocumentReference>")}
              <cac:AccountingSupplierParty><cac:Party><cac:PartyTaxScheme><cbc:CompanyID>RO{fiscalCode}</cbc:CompanyID></cac:PartyTaxScheme>
                <cac:PartyLegalEntity><cbc:RegistrationName>Izvorul Carpaților SA</cbc:RegistrationName></cac:PartyLegalEntity></cac:Party></cac:AccountingSupplierParty>
              <cac:TaxTotal><cbc:TaxAmount currencyID="RON">{Money(vat)}</cbc:TaxAmount>{subtotals}</cac:TaxTotal>
              <cac:LegalMonetaryTotal><cbc:TaxExclusiveAmount currencyID="RON">{Money(net)}</cbc:TaxExclusiveAmount>
                <cbc:TaxInclusiveAmount currencyID="RON">{Money(net + vat)}</cbc:TaxInclusiveAmount><cbc:PayableAmount currencyID="RON">{Money(net + vat)}</cbc:PayableAmount>
              </cac:LegalMonetaryTotal>
              {body}
            </Invoice>
            """;

        string Reason(string category) => category == "S" ? string.Empty
            : (reasonCode is null ? string.Empty : $"<cbc:TaxExemptionReasonCode>{reasonCode}</cbc:TaxExemptionReasonCode>")
                + (reason is null ? string.Empty : $"<cbc:TaxExemptionReason>{reason}</cbc:TaxExemptionReason>");
    }

    private static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    private static string Number(decimal value) => value.ToString(CultureInfo.InvariantCulture);
}
