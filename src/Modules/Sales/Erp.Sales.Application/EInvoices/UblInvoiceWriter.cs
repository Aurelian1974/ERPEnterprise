using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.EInvoices;

// Vanzari V5.3 (02.03, V5 3.7, decizia 2 din plan): XML-ul UBL 2.1 CIUS-RO al facturii emise, din documentul e-Factura. Ordinea elementelor urmeaza schema
// UBL (validarea XSD a ANAF o cere); sumele cu 2 zecimale, cantitatile si preturile cu cel mult 6.

/// <summary>Datele facturii pentru e-Factura, cum le citeste sales.usp_EInvoice_Document.</summary>
public sealed record EInvoiceHeaderRow(long Id, SalesInvoiceKind InvoiceKind, string? Number, DateOnly DocDate, DateOnly? TaxPointDate, DateOnly DueDate,
    string CurrencyCode, decimal ExchangeRate, decimal VatAmountRon, string? BuyerReference, string? CustomerOrderRef, string? ContractRef,
    DateOnly? BillingPeriodFrom, DateOnly? BillingPeriodTo, string? Notes, string? LegalMentions, string PaymentMeansCode, string? PayeeIban,
    SalesInvoiceStatus Status, SalesEInvoiceStatus EInvoiceStatus, int PartnerId, byte[] RowVersion, bool IsReversal = false, short CreditNoteFormat = 381,
    DateOnly? CreditPeriodFrom = null, DateOnly? CreditPeriodTo = null, DiscountPresentation DiscountPresentation = DiscountPresentation.ShownOnLine);

public sealed record EInvoiceSellerRow(string Name, string FiscalCode, bool VatPayer, string? TradeRegisterNo, string Address, string City, string? PostalCode,
    string? CountyCode, string CountryCode);

public sealed record EInvoiceBuyerRow(string Name, string? FiscalCode, bool VatPayer, byte PartnerType, string? Address, string? City, string? PostalCode,
    string? CountyCode, string CountryCode, string? Email, string? Phone);

public sealed record EInvoiceLineRow(short LineNo, string? Name, string? SellerItemCode, string? CustomerItemCode, string UneceCode, decimal Qty,
    decimal UnitPrice, decimal NetAmount, string VatCategoryCode, decimal VatPercent, string? CnCode = null, string? CpvCode = null, bool UneceKnown = true,
    decimal? ListPrice = null);

public sealed record EInvoiceVatRow(string VatCategoryCode, decimal VatRate, decimal TaxableAmount, decimal VatAmount, string? ExemptionReasonCode,
    string? ExemptionReasonText);

public sealed record EInvoicePrepaidRow(string Number, DateOnly DocDate);

public sealed record EInvoiceSource(EInvoiceHeaderRow Header, EInvoiceSellerRow Seller, EInvoiceBuyerRow Buyer, IReadOnlyList<EInvoiceLineRow> Lines,
    IReadOnlyList<EInvoiceVatRow> Vat, IReadOnlyList<EInvoicePrepaidRow> Prepaid);

/// <summary>
/// Documentul e-Factura din datele facturii, cu verificarile locale ale regulilor CIUS-RO care tin de datele nefiscale (adresa, judetul, sectorul in
/// Bucuresti, identificatorul cumparatorului). Persoana fizica primeste identificatorul de 13 zerouri (CNP-ul nu se transmite fara acord inregistrat).
/// </summary>
public static partial class EInvoiceDocuments
{
    public const string AnonymousPersonId = "0000000000000";

    public static (EInvoiceDocumentDto Document, IReadOnlyList<string> Errors) Build(int companyId, EInvoiceSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var h = source.Header;
        var errors = new List<string>();
        // Nota de credit (V6 3.3): tipul 381 are valorile pozitive (documentul insusi inseamna creditare); cu setarea 380 ramane factura cu valori negative.
        var typeCode = h.IsReversal ? (h.CreditNoteFormat == 380 ? UblInvoiceWriter.InvoiceTypeCode : UblInvoiceWriter.CreditNoteTypeCode)
            : UblInvoiceWriter.InvoiceTypeCode;
        var sign = typeCode == UblInvoiceWriter.CreditNoteTypeCode ? -1m : 1m;
        if (h.IsReversal && source.Prepaid.Count == 0 && h.CreditPeriodFrom is null)
        {
            errors.Add("Nota de credit nu are factura sau perioada de referință.");
        }

        var seller = Seller(source.Seller, errors);
        var buyer = Buyer(source.Buyer, errors);
        var allowances = new List<(string Category, decimal Percent, decimal Amount)>();
        var lines = source.Lines.Select(l =>
        {
            var name = (l.Name ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                errors.Add($"Linia {l.LineNo}: denumirea articolului lipsește.");
            }

            if (!l.UneceKnown)
            {
                errors.Add($"Linia {l.LineNo}: codul UM „{l.UneceCode}” nu este în lista UN/ECE acceptată de e-Factura.");
            }

            var (qty, net) = (sign * l.Qty, sign * l.NetAmount);
            var gross = Money(qty * l.UnitPrice);
            var allowance = qty > 0m && gross > net ? gross - Money(net) : 0m;
            // Prezentarea discounturilor regulilor (V2 3.7): 2 = pretul brut (BT-148) si reducerea de pret (BT-147) pe linie; 3 = linia la pretul de lista,
            // iar diferenta trece in reducerile la nivel de document (BG-20). Discountul manual ramane reducere pe linie (BG-27).
            var ruled = qty > 0m && l.ListPrice is { } list && list > l.UnitPrice;
            decimal? grossPrice = ruled && h.DiscountPresentation == DiscountPresentation.ShownOnLine ? l.ListPrice : null;
            var (unit, lineNet) = (l.UnitPrice, Money(net));
            if (ruled && h.DiscountPresentation == DiscountPresentation.SeparateLine)
            {
                var documentPart = Money(qty * (l.ListPrice!.Value - l.UnitPrice));
                (unit, lineNet) = (l.ListPrice!.Value, lineNet + documentPart);
                allowances.Add((l.VatCategoryCode, l.VatPercent, documentPart));
            }

            return new EInvoiceLineDto(l.LineNo, Limit(name, 100, $"Linia {l.LineNo}: denumirea articolului", errors), l.SellerItemCode, l.CustomerItemCode, l.UneceCode, qty, unit, allowance,
                lineNet, l.VatCategoryCode, l.VatPercent, string.IsNullOrWhiteSpace(l.CnCode) ? null : l.CnCode.Replace(" ", "", StringComparison.Ordinal),
                string.IsNullOrWhiteSpace(l.CpvCode) ? null : l.CpvCode, grossPrice);
        }).ToList();
        var documentAllowances = allowances.GroupBy(a => (a.Category, a.Percent))
            .Select(g => new EInvoiceAllowanceDto("Discount comercial", g.Sum(a => a.Amount), g.Key.Category, g.Key.Percent)).Where(a => a.Amount > 0m).ToList();
        var vat = source.Vat.Select(v => new EInvoiceVatBreakdownDto(v.VatCategoryCode, v.VatRate, Money(sign * v.TaxableAmount),
            Money(sign * v.VatAmount),
            v.ExemptionReasonCode, v.ExemptionReasonText)).ToList();
        if (lines.Sum(l => l.NetAmount) - documentAllowances.Sum(a => a.Amount) != vat.Sum(v => v.TaxableAmount))
        {
            errors.Add("Suma liniilor nu este egală cu baza din rezumatul TVA.");
        }

        if (string.IsNullOrWhiteSpace(h.Number))
        {
            errors.Add("Factura nu are număr (nu este validată).");
        }

        var notes = new[] { h.Notes, h.LegalMentions }.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!.Trim()).ToList();
        Limit(h.Notes?.Trim() ?? string.Empty, 300, "Observațiile facturii", errors);
        Limit(h.LegalMentions?.Trim() ?? string.Empty, 300, "Mențiunile legale", errors);
        var document = new EInvoiceDocumentDto(companyId, SalesModule.Code, h.Id, typeCode, h.Number ?? string.Empty, h.DocDate,
            h.TaxPointDate is { } tp && tp != h.DocDate ? tp : null, h.DueDate, h.CurrencyCode.Trim(), h.CurrencyCode.Trim() == "RON" ? null : h.ExchangeRate,
            Money(sign * h.VatAmountRon), seller, buyer, h.BuyerReference, h.CustomerOrderRef, h.ContractRef, h.BillingPeriodFrom ?? h.CreditPeriodFrom,
            h.BillingPeriodTo ?? h.CreditPeriodTo, lines, vat,
            [.. source.Prepaid.Select(p => new EInvoicePrepaidDto(p.Number, p.DocDate))], h.PaymentMeansCode.Trim(), h.PayeeIban, notes,
            Allowances: documentAllowances.Count == 0 ? null : documentAllowances);
        return (document, errors);
    }

    private static EInvoicePartyDto Seller(EInvoiceSellerRow s, List<string> errors)
    {
        var fiscal = Digits(s.FiscalCode);
        var (city, county) = Place("vânzătorului", s.Address, s.City, s.CountyCode, s.CountryCode, errors);
        return new EInvoicePartyDto(s.Name.Trim(), s.VatPayer ? "RO" + fiscal : null, s.VatPayer ? (s.TradeRegisterNo ?? fiscal) : fiscal, Limit(s.Address.Trim(), 150, "Adresa vânzătorului", errors),
            city, s.PostalCode, county, s.CountryCode, null, null);
    }

    private static EInvoicePartyDto Buyer(EInvoiceBuyerRow b, List<string> errors)
    {
        var (city, county) = Place("cumpărătorului", b.Address, b.City, b.CountyCode, b.CountryCode, errors);
        string? vatId = null, legalId;
        if (b.CountryCode == "RO")
        {
            var fiscal = Digits(b.FiscalCode);
            if (b.PartnerType == 4)
            {
                legalId = AnonymousPersonId;
            }
            else
            {
                if (fiscal.Length == 0)
                {
                    errors.Add("Cumpărătorul persoană juridică nu are cod fiscal.");
                }

                vatId = b.VatPayer && fiscal.Length > 0 ? "RO" + fiscal : null;
                legalId = fiscal.Length > 0 ? fiscal : null;
            }
        }
        else
        {
            var code = b.FiscalCode?.Trim().ToUpperInvariant();
            vatId = b.VatPayer ? code : null;
            legalId = b.VatPayer ? null : code;
        }

        return new EInvoicePartyDto(b.Name.Trim(), vatId, legalId, Limit((b.Address ?? string.Empty).Trim(), 150, "Adresa cumpărătorului", errors), city, b.PostalCode, county, b.CountryCode,
            b.Email, b.Phone);
    }

    /// <summary>Localitatea si judetul ISO 3166-2:RO; in Bucuresti localitatea e sectorul (BR-RO-100), luat din localitate sau din adresa.</summary>
    private static (string? City, string? County) Place(string who, string? address, string? city, string? countyCode, string country, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            errors.Add($"Adresa {who}: strada lipsește.");
        }

        if (string.IsNullOrWhiteSpace(city))
        {
            errors.Add($"Adresa {who}: localitatea lipsește.");
        }

        if (country != "RO")
        {
            return (city?.Trim(), null);
        }

        var county = countyCode?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(county))
        {
            errors.Add($"Adresa {who}: codul județului lipsește sau e invalid (regulă CIUS-RO).");
            return (city?.Trim(), null);
        }

        if (county != "B")
        {
            return (city?.Trim(), "RO-" + county);
        }

        var sector = Sector().Match($"{city} {address}");
        if (!sector.Success)
        {
            errors.Add($"Adresa {who}: în București localitatea trebuie să fie sectorul (SECTOR1–SECTOR6, regula BR-RO-100).");
            return (city?.Trim(), "RO-B");
        }

        return ("SECTOR" + sector.Groups[1].Value, "RO-B");
    }

    [GeneratedRegex(@"sector(?:ul)?\s*([1-6])\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Sector();

    private static string Digits(string? fiscal)
    {
        var value = (fiscal ?? string.Empty).Trim().ToUpperInvariant();
        return value.StartsWith("RO", StringComparison.Ordinal) ? value[2..].Trim() : value;
    }

    /// <summary>Limitele RO_CIUS (BR-RO-L100, L150, L300): textul prea lung se refuza, nu se taie (NET-30).</summary>
    private static string Limit(string value, int max, string what, List<string> errors)
    {
        if (value.Length > max)
        {
            errors.Add($"{what}: {value.Length} caractere; e-Factura admite cel mult {max}. Scurtează textul.");
        }

        return value;
    }

    // NET-14, exceptie: e-Factura (EN 16931, CIUS-RO) cere sumele cu doua zecimale si preturile/cantitatile cu cel mult sase
    private static decimal Money(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}

/// <summary>Scrierea XML-ului UBL 2.1 CIUS-RO (EN 16931) al documentului e-Factura.</summary>
public static class UblInvoiceWriter
{
    public const string CustomizationId = "urn:cen.eu:en16931:2017#compliant#urn:efactura.mfinante.ro:CIUS-RO:1.0.1";

    public const string InvoiceTypeCode = "380";
    public const string CreditNoteTypeCode = "381";

    private static readonly XNamespace Inv = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
    private static readonly XNamespace Credit = "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    /// <summary>
    /// Tipul 381 se scrie ca document UBL CreditNote (CreditNoteTypeCode, CreditNoteLine, CreditedQuantity; fara DueDate, cu TaxPointDate inaintea
    /// tipului, cum cere schema); restul, ca Invoice. Facturile initiale ale notei sunt in BillingReference (BT-25).
    /// </summary>
    public static string Write(EInvoiceDocumentDto d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var currency = d.CurrencyCode;
        var lineTotal = d.Lines.Sum(l => l.NetAmount);
        var allowanceTotal = d.Allowances?.Sum(a => a.Amount) ?? 0m;
        var taxExclusive = lineTotal - allowanceTotal;
        var tax = d.VatBreakdown.Sum(v => v.VatAmount);
        var credit = d.InvoiceTypeCode == CreditNoteTypeCode;
        var root = new XElement(credit ? Credit + "CreditNote" : Inv + "Invoice",
            new XAttribute(XNamespace.Xmlns + "cac", Cac), new XAttribute(XNamespace.Xmlns + "cbc", Cbc),
            B("CustomizationID", CustomizationId),
            B("ID", d.Number),
            B("IssueDate", Day(d.IssueDate)),
            !credit && d.DueDate is { } due ? B("DueDate", Day(due)) : null,
            credit && d.TaxPointDate is { } creditTaxPoint ? B("TaxPointDate", Day(creditTaxPoint)) : null,
            B(credit ? "CreditNoteTypeCode" : "InvoiceTypeCode", d.InvoiceTypeCode),
            d.Notes.Select(n => B("Note", n)),
            !credit && d.TaxPointDate is { } tp ? B("TaxPointDate", Day(tp)) : null,
            B("DocumentCurrencyCode", currency),
            currency == "RON" ? null : B("TaxCurrencyCode", "RON"),
            Optional("BuyerReference", d.BuyerReference),
            d.PeriodFrom is { } from && d.PeriodTo is { } to ? A("InvoicePeriod", B("StartDate", Day(from)), B("EndDate", Day(to))) : null,
            string.IsNullOrWhiteSpace(d.OrderReference) ? null : A("OrderReference", B("ID", d.OrderReference!.Trim())),
            d.Prepaid.Select(p => A("BillingReference", A("InvoiceDocumentReference", B("ID", p.Number), B("IssueDate", Day(p.IssueDate))))),
            string.IsNullOrWhiteSpace(d.ContractReference) ? null : A("ContractDocumentReference", B("ID", d.ContractReference!.Trim())),
            d.Pdf is { } pdf ? A("AdditionalDocumentReference", B("ID", d.Number), B("DocumentDescription", "Factura PDF"),
                A("Attachment", new XElement(Cbc + "EmbeddedDocumentBinaryObject", new XAttribute("mimeCode", pdf.MimeCode), new XAttribute("filename", pdf.FileName),
                    Convert.ToBase64String(pdf.Content)))) : null,
            A("AccountingSupplierParty", Party(d.Seller)),
            A("AccountingCustomerParty", Party(d.Buyer)),
            A("PaymentMeans", B("PaymentMeansCode", d.PaymentMeansCode),
                string.IsNullOrWhiteSpace(d.PayeeIban) ? null : A("PayeeFinancialAccount", B("ID", d.PayeeIban!))),
            (d.Allowances ?? []).Select(a => A("AllowanceCharge", B("ChargeIndicator", "false"), B("AllowanceChargeReasonCode", "95"),
                B("AllowanceChargeReason", a.Reason), Amount("Amount", a.Amount, currency), Category("TaxCategory", a.VatCategoryCode, a.VatPercent, null, null))),
            A("TaxTotal", Amount("TaxAmount", tax, currency),
                d.VatBreakdown.Select(v => A("TaxSubtotal", Amount("TaxableAmount", v.TaxableAmount, currency), Amount("TaxAmount", v.VatAmount, currency),
                    Category("TaxCategory", v.VatCategoryCode, v.VatPercent, v.ExemptionReasonCode, v.ExemptionReason)))),
            currency == "RON" ? null : A("TaxTotal", Amount("TaxAmount", d.VatAmountRon, "RON")),
            A("LegalMonetaryTotal", Amount("LineExtensionAmount", lineTotal, currency), Amount("TaxExclusiveAmount", taxExclusive, currency),
                Amount("TaxInclusiveAmount", taxExclusive + tax, currency),
                allowanceTotal == 0m ? null : Amount("AllowanceTotalAmount", allowanceTotal, currency),
                Amount("PayableAmount", taxExclusive + tax, currency)),
            d.Lines.Select(l => Line(l, currency, credit)));
        var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true, OmitXmlDeclaration = false };
        var builder = new StringBuilder();
        using (var writer = XmlWriter.Create(new Utf8StringWriter(builder), settings))
        {
            new XDocument(new XDeclaration("1.0", "UTF-8", null), root).Save(writer);
        }

        return builder.ToString();
    }

    private static XElement Party(EInvoicePartyDto p) => A("Party",
        A("PostalAddress", Optional("StreetName", p.Street), Optional("CityName", p.City), Optional("PostalZone", p.PostalCode),
            Optional("CountrySubentity", p.CountySubentity), A("Country", B("IdentificationCode", p.CountryCode))),
        string.IsNullOrWhiteSpace(p.VatId) ? null : A("PartyTaxScheme", B("CompanyID", p.VatId!), A("TaxScheme", B("ID", "VAT"))),
        A("PartyLegalEntity", B("RegistrationName", p.Name), Optional("CompanyID", p.LegalId)),
        string.IsNullOrWhiteSpace(p.Email) && string.IsNullOrWhiteSpace(p.Phone) ? null
            : A("Contact", Optional("Telephone", p.Phone), Optional("ElectronicMail", p.Email)));

    private static XElement Line(EInvoiceLineDto l, string currency, bool credit) => A(credit ? "CreditNoteLine" : "InvoiceLine",
        B("ID", l.LineNo.ToString(CultureInfo.InvariantCulture)),
        new XElement(Cbc + (credit ? "CreditedQuantity" : "InvoicedQuantity"), new XAttribute("unitCode", l.UneceCode), Number(l.Qty)),
        Amount("LineExtensionAmount", l.NetAmount, currency),
        l.AllowanceAmount == 0m ? null : A("AllowanceCharge", B("ChargeIndicator", "false"), B("AllowanceChargeReasonCode", "95"),
            B("AllowanceChargeReason", "Discount"), Amount("Amount", l.AllowanceAmount, currency)),
        A("Item", B("Name", l.Name),
            string.IsNullOrWhiteSpace(l.BuyerItemCode) ? null : A("BuyersItemIdentification", B("ID", l.BuyerItemCode!)),
            string.IsNullOrWhiteSpace(l.SellerItemCode) ? null : A("SellersItemIdentification", B("ID", l.SellerItemCode!)),
            Classification(l.CnCode, "TSP"), Classification(l.CpvCode, "STI"),
            Category("ClassifiedTaxCategory", l.VatCategoryCode, l.VatPercent, null, null)),
        A("Price", Amount("PriceAmount", l.UnitPrice, currency, money: false),
            l.GrossPrice is { } grossPrice && grossPrice > l.UnitPrice
                ? A("AllowanceCharge", B("ChargeIndicator", "false"), Amount("Amount", grossPrice - l.UnitPrice, currency, money: false),
                    Amount("BaseAmount", grossPrice, currency, money: false))
                : null));

    /// <summary>Clasificarea articolului (BT-158): codul NC cu schema TSP, codul CPV cu schema STI (UNTDID 7143), daca exista.</summary>
    private static XElement? Classification(string? code, string scheme) => string.IsNullOrWhiteSpace(code) ? null
        : A("CommodityClassification", new XElement(Cbc + "ItemClassificationCode", new XAttribute("listID", scheme), code));

    /// <summary>
    /// Categoria de TVA: categoria O (in afara sferei) nu are cota (BR-O-05); motivul de scutire doar pe categoriile scutite. Doar codurile listei CEF
    /// (VATEX-…) merg in BT-121; un motiv national fara cod VATEX (RO-286-4-B, penalitatile) merge ca text (BT-120).
    /// </summary>
    private static XElement Category(string name, string code, decimal percent, string? reasonCode, string? reason)
    {
        if (reasonCode is not null && !reasonCode.StartsWith("VATEX-", StringComparison.Ordinal))
        {
            reasonCode = null;
        }

        return CategoryElement(name, code, percent, reasonCode, reason);
    }

    private static XElement CategoryElement(string name, string code, decimal percent, string? reasonCode, string? reason) => A(name,
        B("ID", code),
        code == "O" ? null : B("Percent", Number(percent)),
        code is "S" or "Z" or "L" or "M" ? null : Optional("TaxExemptionReasonCode", reasonCode),
        code is "S" or "Z" or "L" or "M" || !string.IsNullOrWhiteSpace(reasonCode) ? null : Optional("TaxExemptionReason", reason),
        A("TaxScheme", B("ID", "VAT")));

    private static XElement Amount(string name, decimal value, string currency, bool money = true) =>
        // NET-14, exceptie: e-Factura (EN 16931, CIUS-RO) cere sumele cu doua zecimale si preturile/cantitatile cu cel mult sase
        new(Cbc + name, new XAttribute("currencyID", currency), money ? Math.Round(value, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture)
            : Number(value));

    // NET-14, exceptie: e-Factura (EN 16931, CIUS-RO) cere sumele cu doua zecimale si preturile/cantitatile cu cel mult sase
    private static string Number(decimal value) => Math.Round(value, 6, MidpointRounding.AwayFromZero).ToString("0.######", CultureInfo.InvariantCulture);

    private static string Day(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static XElement A(string name, params object?[] content) => new(Cac + name, content.Where(c => c is not null));

    private static XElement B(string name, string value) => new(Cbc + name, value);

    private static XElement? Optional(string name, string? value) => string.IsNullOrWhiteSpace(value) ? null : B(name, value.Trim());

    private sealed class Utf8StringWriter(StringBuilder builder) : StringWriter(builder, CultureInfo.InvariantCulture)
    {
        public override Encoding Encoding => new UTF8Encoding(false);
    }
}
