using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using Erp.Core.Contracts;

namespace Erp.Integrations.Domain;

/// <summary>Antetul unei facturi UBL din arhiva SPV (02.14, 4.6; I5): numarul, data, partile, moneda si totalurile.</summary>
public sealed record SpvInvoiceHeader(string InvoiceNumber, DateOnly IssueDate, string? SupplierFiscalCode, string? SupplierName, string? BuyerFiscalCode,
    string? BuyerName, string CurrencyCode, decimal TaxExclusiveAmount, decimal VatAmount, decimal TotalAmount, bool IsCreditNote);

/// <summary>
/// Citeste antetul facturii din ZIP-ul SPV (factura si semnatura MF, <c>semnatura_*.xml</c>, ignorata) sau dintr-un XML. Un continut care nu e o factura
/// UBL (de exemplu arhiva cu erori a unui mesaj E) intoarce null. Nota de credit (CreditNote sau tipul 381) are valorile negative.
/// </summary>
public static class SpvInvoiceReader
{
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";

    public static SpvInvoiceHeader? Read(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length > 4 && content[0] == (byte)'P' && content[1] == (byte)'K')
        {
            if (ArchiveLimits.ExpandsBeyond(content, ArchiveLimits.MaxInvoiceArchiveBytes))
            {
                return null;
            }

            try
            {
                using var zip = new ZipArchive(new MemoryStream(content), ZipArchiveMode.Read);
                foreach (var entry in zip.Entries.Where(e => e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
                    && !e.Name.StartsWith("semnatura", StringComparison.OrdinalIgnoreCase)))
                {
                    using var stream = entry.Open();
                    if (Parse(stream) is { } header)
                    {
                        return header;
                    }
                }
            }
            catch (InvalidDataException)
            {
                return null;
            }

            return null;
        }

        using var xml = new MemoryStream(content);
        return Parse(xml);
    }

    /// <summary>CUI-ul fara prefixul RO si fara spatii (ca in Nucleu si in Achizitii).</summary>
    public static string? NormalizeFiscalCode(string? value)
    {
        var clean = Clean(value)?.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        return clean is not null && clean.StartsWith("RO", StringComparison.Ordinal) ? clean[2..] : clean;
    }

    private static SpvInvoiceHeader? Parse(Stream stream)
    {
        XDocument doc;
        try
        {
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            doc = XDocument.Load(reader, LoadOptions.None);
        }
        catch (XmlException)
        {
            return null;
        }

        var root = doc.Root;
        if (root is null || root.Name.LocalName is not ("Invoice" or "CreditNote"))
        {
            return null;
        }

        var credit = root.Name.LocalName == "CreditNote" || Text(root, Cbc + "InvoiceTypeCode") == "381";
        var number = Clean(Text(root, Cbc + "ID"));
        var date = DateOnly.TryParseExact(Text(root, Cbc + "IssueDate")?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : (DateOnly?)null;
        if (number is null || date is null)
        {
            return null;
        }

        var currency = (Clean(Text(root, Cbc + "DocumentCurrencyCode")) ?? "RON").ToUpperInvariant();
        var supplier = root.Element(Cac + "AccountingSupplierParty")?.Element(Cac + "Party");
        var buyer = root.Element(Cac + "AccountingCustomerParty")?.Element(Cac + "Party");
        var totals = root.Element(Cac + "LegalMonetaryTotal");
        var net = Amount(totals, "TaxExclusiveAmount") ?? Amount(totals, "LineExtensionAmount") ?? 0m;
        var total = Amount(totals, "TaxInclusiveAmount") ?? Amount(totals, "PayableAmount") ?? net;

        // TVA in moneda documentului: TaxTotal cu moneda documentului (al doilea TaxTotal, in RON, apare la facturile in valuta).
        var vat = root.Elements(Cac + "TaxTotal").Select(t => t.Element(Cbc + "TaxAmount"))
            .Where(a => a is not null && string.Equals(a.Attribute("currencyID")?.Value ?? currency, currency, StringComparison.OrdinalIgnoreCase))
            .Select(a => Decimal(a!.Value)).FirstOrDefault() ?? total - net;
        var sign = credit ? -1m : 1m;
        return new SpvInvoiceHeader(number, date.Value, FiscalCode(supplier), PartyName(supplier), FiscalCode(buyer), PartyName(buyer), currency,
            sign * Math.Abs(net), sign * Math.Abs(vat), sign * Math.Abs(total), credit);
    }

    private static string? FiscalCode(XElement? party) =>
        NormalizeFiscalCode(Text(party?.Element(Cac + "PartyTaxScheme"), Cbc + "CompanyID") ?? Text(party?.Element(Cac + "PartyLegalEntity"), Cbc + "CompanyID"));

    private static string? PartyName(XElement? party) =>
        Clean(Text(party?.Element(Cac + "PartyLegalEntity"), Cbc + "RegistrationName") ?? Text(party?.Element(Cac + "PartyName"), Cbc + "Name"));

    private static decimal? Amount(XElement? parent, string name) => Decimal(parent?.Element(Cbc + name)?.Value);

    private static string? Text(XElement? parent, XName name) => parent?.Element(name)?.Value;

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static decimal? Decimal(string? value) =>
        decimal.TryParse(value?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null;
}
