using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Erp.Core.Contracts;

namespace Erp.Purchasing.Application.Invoices;

/// <summary>O factură e-Factura citită din UBL 2.1 / CIUS-RO (A5 3.1): antetul, referințele și liniile, așa cum le-a trimis furnizorul.</summary>
public sealed record UblInvoice(string InvoiceNo, DateOnly IssueDate, DateOnly? DueDate, string InvoiceTypeCode, string CurrencyCode, string? SupplierFiscalCode,
    string? SupplierName, string? BuyerFiscalCode, string? OrderReference, string? DespatchReference, string? BillingReference, decimal NetAmount, decimal VatAmount,
    decimal TotalAmount, IReadOnlyList<UblInvoiceLine> Lines)
{
    /// <summary>Nota de credit (381) sau documentul CreditNote: cantitățile și valorile se iau cu minus.</summary>
    public bool IsCreditNote => InvoiceTypeCode == "381";
}

/// <summary>O linie a facturii; motivul scutirii (BT-121 codul, BT-120 textul) e cel scris de furnizor pentru categoria de TVA a liniei.</summary>
public sealed record UblInvoiceLine(short LineNo, string? SellerItemCode, string? BuyerItemCode, string? Gtin, string Name, string? UneceCode, decimal Qty, decimal UnitPrice,
    decimal NetAmount, string VatCategory, decimal VatRatePct, string? VatExemptionReasonCode, string? VatExemptionReason);

/// <summary>Un fișier încărcat în inbox: XML-ul facturii și indexul SPV (din numele arhivei descărcate) sau o cheie calculată din conținut.</summary>
public sealed record UblFile(string IndexNo, string Xml);

/// <summary>
/// Citirea e-Facturii (A5 4.1, decizia 2: încărcarea manuală): XML-ul UBL (Invoice sau CreditNote, CIUS-RO) sau arhiva ZIP descărcată din SPV, care conține XML-ul facturii și
/// semnătura MF. Numele arhivei SPV e indexul mesajului; fără el, indexul e „MAN-” + amprenta conținutului, ca reîncărcarea aceluiași fișier să fie recunoscută.
/// </summary>
public static class UblInvoiceReader
{
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";

    /// <summary>Fișierele de factură din conținutul încărcat: XML direct sau ZIP (fără semnăturile semnatura_*.xml).</summary>
    public static IReadOnlyList<UblFile> Unpack(string fileName, byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length > 4 && content[0] == (byte)'P' && content[1] == (byte)'K')
        {
            if (ArchiveLimits.ExpandsBeyond(content, ArchiveLimits.MaxInvoiceArchiveBytes))
            {
                throw Invalid("Arhiva dezarhivată depășește 50 MB.");
            }

            var baseIndex = Path.GetFileNameWithoutExtension(fileName ?? string.Empty);
            var invoices = ReadArchive(content);
            return [.. invoices.Select((xml, i) => new UblFile(IndexFor(invoices.Count == 1 && IsSpvIndex(baseIndex) ? baseIndex : null, xml, i), xml))];
        }

        var text = DecodeText(content);
        var name = Path.GetFileNameWithoutExtension(fileName ?? string.Empty);
        return [new UblFile(IndexFor(IsSpvIndex(name) ? name : null, text, 0), text)];
    }

    private static List<string> ReadArchive(byte[] content)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(content), ZipArchiveMode.Read);
            return zip.Entries
                .Where(e => e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) && !e.Name.StartsWith("semnatura", StringComparison.OrdinalIgnoreCase))
                .Select(e =>
                {
                    using var reader = new StreamReader(e.Open(), Encoding.UTF8);
                    return reader.ReadToEnd();
                })
                .ToList();
        }
        catch (InvalidDataException)
        {
            throw Invalid("Arhiva ZIP nu poate fi citită.");
        }
    }

    public static UblInvoice Parse(string xml)
    {
        XDocument doc;
        try
        {
            doc = ExternalXml.Parse(xml);
        }
        catch (XmlException ex)
        {
            throw Invalid($"Fișierul nu este un XML valid: {ex.Message}");
        }

        var root = doc.Root ?? throw Invalid("Fișierul XML e gol.");
        var credit = root.Name.LocalName == "CreditNote";
        if (root.Name.LocalName is not ("Invoice" or "CreditNote"))
        {
            throw Invalid("Fișierul nu este o factură e-Factura (UBL Invoice sau CreditNote).");
        }

        var typeCode = Text(root, Cbc + (credit ? "CreditNoteTypeCode" : "InvoiceTypeCode")) ?? (credit ? "381" : "380");
        if (credit)
        {
            typeCode = "381";
        }

        var sign = typeCode == "381" ? -1m : 1m;
        var supplier = root.Element(Cac + "AccountingSupplierParty")?.Element(Cac + "Party");
        var buyer = root.Element(Cac + "AccountingCustomerParty")?.Element(Cac + "Party");
        var totals = root.Element(Cac + "LegalMonetaryTotal");
        var net = Amount(totals, "TaxExclusiveAmount") ?? Amount(totals, "LineExtensionAmount") ?? 0m;
        var total = Amount(totals, "TaxInclusiveAmount") ?? Amount(totals, "PayableAmount") ?? net;
        var vat = root.Elements(Cac + "TaxTotal").Select(t => Decimal(t.Element(Cbc + "TaxAmount")?.Value)).FirstOrDefault() ?? total - net;
        // Motivul scutirii stă în totalul de TVA al categoriei (EN 16931: un singur total pe categorie la 0%); unii furnizori îl scriu și pe linie, atunci e al ei.
        var categories = root.Elements(Cac + "TaxTotal").Elements(Cac + "TaxSubtotal").Elements(Cac + "TaxCategory").ToList();
        var lineName = credit ? "CreditNoteLine" : "InvoiceLine";
        var quantityName = credit ? "CreditedQuantity" : "InvoicedQuantity";
        var lines = root.Elements(Cac + lineName).Select((l, i) =>
        {
            var item = l.Element(Cac + "Item");
            var quantity = l.Element(Cbc + quantityName);
            var tax = item?.Element(Cac + "ClassifiedTaxCategory");
            var qty = Decimal(quantity?.Value) ?? 0m;
            var lineNet = Decimal(l.Element(Cbc + "LineExtensionAmount")?.Value) ?? 0m;
            var price = Decimal(l.Element(Cac + "Price")?.Element(Cbc + "PriceAmount")?.Value) ?? (qty == 0m ? 0m : lineNet / qty);
            var standard = item?.Element(Cac + "StandardItemIdentification")?.Element(Cbc + "ID");
            var category = Clean(Text(tax, Cbc + "ID")) ?? "S";
            var total = categories.FirstOrDefault(c => string.Equals(Clean(Text(c, Cbc + "ID")), category, StringComparison.Ordinal));
            return new UblInvoiceLine((short)(i + 1), Text(item?.Element(Cac + "SellersItemIdentification"), Cbc + "ID"),
                Text(item?.Element(Cac + "BuyersItemIdentification"), Cbc + "ID"), standard?.Attribute("schemeID")?.Value is null or "0160" ? Clean(standard?.Value) : null,
                Clean(Text(item, Cbc + "Name")) ?? $"Linia {i + 1}", Clean(quantity?.Attribute("unitCode")?.Value), sign * qty, price, sign * lineNet,
                category, Decimal(Text(tax, Cbc + "Percent")) ?? 0m, Reason("TaxExemptionReasonCode")?.ToUpperInvariant(), Reason("TaxExemptionReason"));

            string? Reason(string name) => Clean(Text(tax, Cbc + name)) ?? Clean(Text(total, Cbc + name));
        }).ToList();

        return new UblInvoice(Clean(Text(root, Cbc + "ID")) ?? throw Invalid("Factura nu are număr (cbc:ID)."), Date(Text(root, Cbc + "IssueDate"))
            ?? throw Invalid("Factura nu are data emiterii (cbc:IssueDate)."), Date(Text(root, Cbc + "DueDate")
            ?? root.Element(Cac + "PaymentMeans")?.Element(Cbc + "PaymentDueDate")?.Value), typeCode,
            (Clean(Text(root, Cbc + "DocumentCurrencyCode")) ?? "RON").ToUpperInvariant(), FiscalCode(supplier), Clean(PartyName(supplier)), FiscalCode(buyer),
            Clean(Text(root.Element(Cac + "OrderReference"), Cbc + "ID")), Clean(Text(root.Element(Cac + "DespatchDocumentReference"), Cbc + "ID")),
            Clean(Text(root.Element(Cac + "BillingReference")?.Element(Cac + "InvoiceDocumentReference"), Cbc + "ID")), sign * net, sign * vat, sign * total, lines);
    }

    /// <summary>CUI-ul fără prefixul RO și fără spații, ca în Nucleu.</summary>
    public static string? NormalizeFiscalCode(string? value)
    {
        var clean = Clean(value)?.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        return clean is not null && clean.StartsWith("RO", StringComparison.Ordinal) ? clean[2..] : clean;
    }

    private static string? FiscalCode(XElement? party) =>
        NormalizeFiscalCode(Text(party?.Element(Cac + "PartyTaxScheme"), Cbc + "CompanyID") ?? Text(party?.Element(Cac + "PartyLegalEntity"), Cbc + "CompanyID"));

    private static string? PartyName(XElement? party) =>
        Text(party?.Element(Cac + "PartyLegalEntity"), Cbc + "RegistrationName") ?? Text(party?.Element(Cac + "PartyName"), Cbc + "Name");

    private static bool IsSpvIndex(string value) => value.Length is >= 5 and <= 20 && value.All(char.IsDigit);

    private static string IndexFor(string? spvIndex, string xml, int position)
    {
        if (spvIndex is not null)
        {
            return spvIndex;
        }

        var hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(xml));
        return "MAN-" + Convert.ToHexString(hash)[..16] + (position == 0 ? string.Empty : $"-{position}");
    }

    private static string DecodeText(byte[] content)
    {
        var text = Encoding.UTF8.GetString(content);
        return text.Length > 0 && text[0] == '﻿' ? text[1..] : text;
    }

    private static decimal? Amount(XElement? parent, string name) => Decimal(parent?.Element(Cbc + name)?.Value);

    private static string? Text(XElement? parent, XName name) => parent?.Element(name)?.Value;

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static decimal? Decimal(string? value) =>
        decimal.TryParse(value?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null;

    private static DateOnly? Date(string? value) =>
        DateOnly.TryParseExact(value?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    private static ErpException Invalid(string message) => new(ErpErrorKind.Validation, "PURCH_INBOX_INVALID_XML", message);
}
