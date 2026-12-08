using System.Globalization;

namespace Erp.Integrations.Domain;

/// <summary>Tipul cererii catre ANAF (02.14, 3.3).</summary>
public enum AnafRequestKind : byte
{
    EInvoice = 1,
    EInvoiceCreditNote = 2,
    ETransportNotification = 3,
    ETransportCorrection = 4,
    ETransportDeletion = 5,
    ETransportConfirmation = 6,
    ETransportVehicleChange = 7,
}

/// <summary>Starea cererii catre ANAF (02.14, 3.3).</summary>
public enum AnafRequestStatus : byte
{
    Queued = 1,
    Uploaded = 2,
    Processed = 3,
    Rejected = 4,
    TransmissionError = 5,
    Abandoned = 6,
}

/// <summary>
/// Regulile incarcarii e-Factura (02.14, 4.3 pasul 2; ghidul API e-Factura, 9.1): standardul dupa tipul documentului, endpoint-ul (upload sau uploadb2c)
/// si parametrii extern/autofactura, CIF-ul cumparatorului pentru cautarea in lista de mesaje si pauzele dintre reincercari.
/// </summary>
public static class AnafEInvoiceRules
{
    public const string CreditNoteTypeCode = "381";

    public const string SelfBillingTypeCode = "389";

    /// <summary>Pauzele dupa incercarile esuate: 1, 5, 15, 60 de minute, apoi din ora in ora (3.3).</summary>
    public static TimeSpan Backoff(int attempts) => attempts switch
    {
        <= 1 => TimeSpan.FromMinutes(1),
        2 => TimeSpan.FromMinutes(5),
        3 => TimeSpan.FromMinutes(15),
        _ => TimeSpan.FromMinutes(60),
    };

    public static AnafRequestKind Kind(string invoiceTypeCode) =>
        invoiceTypeCode == CreditNoteTypeCode ? AnafRequestKind.EInvoiceCreditNote : AnafRequestKind.EInvoice;

    /// <summary>
    /// Calea relativa la adresa API a mediului: FCTEL/rest/upload?standard=UBL|CN&amp;cif=…, cu extern=DA pentru cumparatorul strain (fara CUI/NIF roman)
    /// si autofactura=DA la autofacturare (389); uploadb2c pentru persoana fizica romana (fara cod de TVA, cu CNP de 13 cifre).
    /// </summary>
    public static string Endpoint(string invoiceTypeCode, string sellerCif, string buyerCountryCode, string? buyerVatId, string? buyerLegalId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sellerCif);
        var standard = invoiceTypeCode == CreditNoteTypeCode ? "CN" : "UBL";
        var foreign = !string.Equals(buyerCountryCode, "RO", StringComparison.OrdinalIgnoreCase);
        var b2c = !foreign && string.IsNullOrWhiteSpace(buyerVatId) && Digits(buyerLegalId) is { Length: 13 };
        var path = $"FCTEL/rest/{(b2c ? "uploadb2c" : "upload")}?standard={standard}&cif={Digits(sellerCif)}";
        if (foreign)
        {
            path += "&extern=DA";
        }

        if (invoiceTypeCode == SelfBillingTypeCode)
        {
            path += "&autofactura=DA";
        }

        return path;
    }

    /// <summary>CIF-ul roman al cumparatorului (fara prefixul RO), din codul de TVA sau identificatorul legal; null pentru strain sau persoana fizica.</summary>
    public static string? BuyerCif(string buyerCountryCode, string? buyerVatId, string? buyerLegalId)
    {
        if (!string.Equals(buyerCountryCode, "RO", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var cif = Digits(buyerVatId) ?? Digits(buyerLegalId);
        return cif is { Length: >= 2 and <= 10 } ? cif : null;
    }

    /// <summary>Doar cifrele (fara RO, spatii, liniute); null daca nu raman cifre.</summary>
    public static string? Digits(string? value)
    {
        var digits = value is null ? string.Empty : string.Concat(value.Where(char.IsAsciiDigit));
        return digits.Length == 0 ? null : digits;
    }

    /// <summary>Data ANAF „yyyyMMddHHmm” (ora Romaniei) in UTC; null daca nu se poate citi.</summary>
    public static DateTime? ParseAnafTime(string? value, TimeZoneInfo romania)
    {
        ArgumentNullException.ThrowIfNull(romania);
        return DateTime.TryParseExact(value, "yyyyMMddHHmm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)
            ? TimeZoneInfo.ConvertTimeToUtc(local, romania)
            : null;
    }
}
