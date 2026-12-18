using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Erp.Core.Contracts;
using Erp.Integrations.Domain;
using Erp.Sales.Contracts;

namespace Erp.Integrations.Application.ETransport;

/// <summary>Organizatorul transportului cand declaratia nu are transportator (transport propriu): firma declaranta.</summary>
public sealed record ETransportOrganizer(string CountryCode, string? Code, string Name);

/// <summary>
/// XML-ul RO e-Transport dupa schema v2 (<c>schema_ETR_v2_20230126.xsd</c>, namespace <c>mfp:anaf:dgti:eTransport:declaratie:v2</c>; 02.14, 4.7):
/// notificarea (NOT), corectia (notificarea completa cu <c>corectie uit</c>, COR), stergerea (DEL), confirmarea (CON) si schimbarea vehiculului (MVH).
/// Datele care lipsesc pentru schema se raporteaza toate odata (55502), fara a trimite un XML pe care ANAF l-ar respinge.
/// </summary>
public static class ETransportXml
{
    public static readonly XNamespace Ns = "mfp:anaf:dgti:eTransport:declaratie:v2";

    /// <summary>Tipul documentului de transport: 30 aviz de insotire a marfii.</summary>
    public const string DeliveryNoteDocument = "30";

    /// <summary>Confirmarea sosirii: 10 confirmat (20 partial, 30 infirmat).</summary>
    public const string Confirmed = "10";

    public static string Notification(ETransportDeclarationDto d, string declarantCif, ETransportOrganizer organizer)
    {
        ArgumentNullException.ThrowIfNull(d);
        ArgumentNullException.ThrowIfNull(organizer);
        var errors = new List<string>();
        var notification = new XElement(Ns + "notificare", new XAttribute("codTipOperatiune", d.OperationTypeCode));
        if (d.Lines.Count == 0)
        {
            errors.Add("Declarația nu are bunuri transportate.");
        }

        foreach (var (line, i) in d.Lines.Select((l, i) => (l, i + 1)))
        {
            var goods = new XElement(Ns + "bunuriTransportate", new XAttribute("codScopOperatiune", d.PurposeCode));
            var cn = Digits(line.CnCode);
            if (cn is { Length: 4 or 6 or 8 })
            {
                goods.Add(new XAttribute("codTarifar", cn));
            }
            else if (!string.IsNullOrWhiteSpace(line.CnCode))
            {
                errors.Add($"Linia {i}: codul tarifar {line.CnCode} nu are 4, 6 sau 8 cifre.");
            }

            goods.Add(new XAttribute("denumireMarfa", Text(line.Name, 200) ?? Missing(errors, $"Linia {i}: denumirea mărfii lipsește.")));
            goods.Add(new XAttribute("cantitate", Positive(line.Qty, errors, $"Linia {i}: cantitatea trebuie să fie pozitivă.")));
            goods.Add(new XAttribute("codUnitateMasura", Unit(line.UneceUomCode) ?? Missing(errors, $"Linia {i}: unitatea de măsură UN/ECE lipsește.")));
            if (Indicator.Round(line.NetWeightKg, 2) > 0m)
            {
                goods.Add(new XAttribute("greutateNeta", Amount(line.NetWeightKg)));
            }

            goods.Add(new XAttribute("greutateBruta", Positive(line.GrossWeightKg, errors, $"Linia {i}: masa brută trebuie să fie pozitivă.")));
            goods.Add(new XAttribute("valoareLeiFaraTva", Amount(Math.Max(line.ValueRon, 0m))));
            notification.Add(goods);
        }

        notification.Add(Party("partenerComercial", "codTara", "cod", "denumire", d.Partner.CountryCode, d.Partner.TaxId, d.Partner.Name, errors, "partenerului"));

        var transport = new XElement(Ns + "dateTransport", new XAttribute("nrVehicul", Vehicle(d.VehicleNo) ?? Missing(errors, "Numărul vehiculului lipsește sau nu e valid.")));
        if (Vehicle(d.TrailerNo) is { } trailer)
        {
            transport.Add(new XAttribute("nrRemorca1", trailer));
        }

        var carrier = d.Carrier is { } c ? new ETransportOrganizer(c.CountryCode, c.TaxId, c.Name) : organizer;
        transport.Add(new XAttribute("codTaraOrgTransport", Country(carrier.CountryCode)));
        if (Code(carrier.CountryCode, carrier.Code) is { } carrierCode)
        {
            transport.Add(new XAttribute("codOrgTransport", carrierCode));
        }

        transport.Add(new XAttribute("denumireOrgTransport", Text(carrier.Name, 200) ?? Missing(errors, "Denumirea organizatorului transportului lipsește.")));
        transport.Add(new XAttribute("dataTransport", Day(d.TransportDate)));
        notification.Add(transport);

        notification.Add(Place("locStartTraseuRutier", d.Loading, errors, "încărcare"));
        notification.Add(Place("locFinalTraseuRutier", d.Unloading, errors, "descărcare"));

        var document = new XElement(Ns + "documenteTransport", new XAttribute("tipDocument", DeliveryNoteDocument));
        if (Text(d.DocumentNumber, 50) is { } number)
        {
            document.Add(new XAttribute("numarDocument", number));
        }

        document.Add(new XAttribute("dataDocument", Day(d.DocumentDate ?? d.TransportDate)));
        notification.Add(document);

        if (errors.Count > 0)
        {
            throw new ErpException(ErpErrorKind.Validation, ETransportRules.IncompleteCode, "Declarația e-Transport este incompletă: " + string.Join(" ", errors));
        }

        return Write(Root(declarantCif, Text(d.DocumentNumber, 50) ?? $"{d.SourceDocumentType}-{d.SourceDocumentId}", notification));
    }

    /// <summary>Corectia: notificarea anterioara (ultima prelucrata a UIT-ului), cu <c>corectie uit</c> si datele de transport schimbate.</summary>
    public static string Correction(string previousXml, string uit, ETransportCorrectionDto correction)
    {
        ArgumentNullException.ThrowIfNull(correction);
        var doc = Parse(previousXml);
        var notification = doc.Root?.Element(Ns + "notificare") ?? throw Invalid("Declarația anterioară nu are notificarea.");
        notification.Element(Ns + "corectie")?.Remove();
        notification.AddFirst(new XElement(Ns + "corectie", new XAttribute("uit", Uit(uit))));
        var transport = notification.Element(Ns + "dateTransport") ?? throw Invalid("Declarația anterioară nu are datele de transport.");
        if (correction.VehicleNo is not null)
        {
            transport.SetAttributeValue("nrVehicul", Vehicle(correction.VehicleNo) ?? throw Invalid("Numărul vehiculului nu e valid."));
        }

        if (correction.TrailerNo is not null)
        {
            transport.SetAttributeValue("nrRemorca1", Vehicle(correction.TrailerNo));
        }

        if (correction.TransportDate is { } date)
        {
            transport.SetAttributeValue("dataTransport", Day(date));
        }

        return Write(doc.Root!);
    }

    public static string Deletion(string declarantCif, string uit) =>
        Write(Root(declarantCif, null, new XElement(Ns + "stergere", new XAttribute("uit", Uit(uit)))));

    public static string Confirmation(string declarantCif, string uit, string? notes) =>
        Write(Root(declarantCif, null, new XElement(Ns + "confirmare", new XAttribute("uit", Uit(uit)), new XAttribute("tipConfirmare", Confirmed),
            Text(notes, 200) is { } n ? new XAttribute("observatii", n) : null)));

    /// <summary>Schimbarea vehiculului; momentul e ora locala a Romaniei, fara fus orar (ca in exemplele ANAF).</summary>
    public static string VehicleChange(string declarantCif, string uit, string vehicleNo, string? trailerNo, DateTime changedAtLocal) =>
        Write(Root(declarantCif, null, new XElement(Ns + "modifVehicul", new XAttribute("uit", Uit(uit)),
            new XAttribute("dataModificare", changedAtLocal.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)),
            new XAttribute("nrVehicul", Vehicle(vehicleNo) ?? throw Invalid("Numărul vehiculului nu e valid.")),
            Vehicle(trailerNo) is { } t ? new XAttribute("nrRemorca1", t) : null)));

    /// <summary>Data transportului si tipul operatiunii dintr-o notificare (pentru valabilitatea UIT-ului dupa corectie).</summary>
    public static (DateOnly? TransportDate, string? OperationTypeCode) Read(string xml)
    {
        var root = Parse(xml).Root;
        var notification = root?.Element(Ns + "notificare");
        var date = notification?.Element(Ns + "dateTransport")?.Attribute("dataTransport")?.Value;
        return (DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null,
            notification?.Attribute("codTipOperatiune")?.Value);
    }

    /// <summary>UIT-ul: 16 caractere, majuscule.</summary>
    public static string Uit(string uit)
    {
        var clean = (uit ?? string.Empty).Trim().ToUpperInvariant();
        return clean.Length == 16 ? clean : throw Invalid($"Codul UIT {uit} nu are 16 caractere.");
    }

    private static XElement Root(string declarantCif, string? reference, XElement body)
    {
        var root = new XElement(Ns + "eTransport", new XAttribute("codDeclarant", AnafEInvoiceRules.Digits(declarantCif) ?? throw Invalid("CIF-ul firmei lipsește.")));
        if (reference is not null)
        {
            root.Add(new XAttribute("refDeclarant", reference));
        }

        root.Add(body);
        return root;
    }

    private static XElement Party(string element, string countryAttribute, string codeAttribute, string nameAttribute, string countryCode, string? code,
        string name, List<string> errors, string who)
    {
        var party = new XElement(Ns + element, new XAttribute(countryAttribute, Country(countryCode)));
        if (Code(countryCode, code) is { } c)
        {
            party.Add(new XAttribute(codeAttribute, c));
        }

        party.Add(new XAttribute(nameAttribute, Text(name, 200) ?? Missing(errors, $"Denumirea {who} lipsește.")));
        return party;
    }

    private static XElement Place(string element, ETransportPlaceDto? place, List<string> errors, string what)
    {
        var result = new XElement(Ns + element);
        if (place is null)
        {
            errors.Add($"Locul de {what} lipsește.");
            return result;
        }

        if (string.Equals(Country(place.CountryCode), "RO", StringComparison.Ordinal))
        {
            var county = ETransportRules.CountyCode(place.CountyCode);
            if (county is null)
            {
                errors.Add($"Județul locului de {what} lipsește sau nu e cunoscut ({place.CountyCode}).");
            }

            result.Add(new XElement(Ns + "locatie", new XAttribute("codJudet", county ?? 0),
                new XAttribute("denumireLocalitate", Text(place.City, 100) ?? Missing(errors, $"Localitatea locului de {what} lipsește.")),
                new XAttribute("denumireStrada", Text(place.Street, 100) ?? Missing(errors, $"Strada locului de {what} lipsește."))));
        }
        else if (Digits(place.BorderPointCode) is { } ptf)
        {
            result.Add(new XAttribute("codPtf", ptf));
        }
        else if (Digits(place.CustomsOfficeCode) is { } office)
        {
            result.Add(new XAttribute("codBirouVamal", office));
        }
        else
        {
            errors.Add($"Locul de {what} din afara țării cere punctul de trecere a frontierei sau biroul vamal.");
        }

        return result;
    }

    private static string Write(XElement root)
    {
        var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true, OmitXmlDeclaration = false };
        using var buffer = new MemoryStream();
        using (var writer = XmlWriter.Create(buffer, settings))
        {
            new XDocument(new XDeclaration("1.0", "UTF-8", null), root).Save(writer);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static XDocument Parse(string xml)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            return XDocument.Load(reader);
        }
        catch (XmlException ex)
        {
            throw Invalid($"Declarația anterioară nu se poate citi: {ex.Message}");
        }
    }

    private static string Country(string? code) => (code ?? "RO").Trim().ToUpperInvariant();

    /// <summary>Codul fiscal: la parteneri romani doar cifrele (fara RO), la straini identificatorul ca atare (cel mult 30 de caractere).</summary>
    private static string? Code(string? country, string? code) =>
        string.Equals(Country(country), "RO", StringComparison.Ordinal) ? Digits(code) : Text(code, 30);

    private static string? Vehicle(string? value)
    {
        var clean = new string([.. (value ?? string.Empty).ToUpperInvariant().Where(char.IsAsciiLetterOrDigit)]);
        return clean.Length is >= 2 and <= 20 ? clean : null;
    }

    private static string? Unit(string? value)
    {
        var clean = (value ?? string.Empty).Trim().ToUpperInvariant();
        return clean.Length is 2 or 3 && clean.All(char.IsAsciiLetterOrDigit) ? clean : null;
    }

    private static string? Digits(string? value) => AnafEInvoiceRules.Digits(value);

    private static string? Text(string? value, int max)
    {
        var clean = string.Join(' ', (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return clean.Length == 0 ? null : clean.Length > max ? clean[..max] : clean;
    }

    private static string Positive(decimal value, List<string> errors, string error)
    {
        // NET-14, exceptie: schema e-Transport primeste cantitatea, greutatea si valoarea cu cel mult doua zecimale
        var rounded = Math.Round(value, 2, MidpointRounding.AwayFromZero);
        if (rounded <= 0m)
        {
            errors.Add(error);
        }

        return Amount(rounded);
    }

    // NET-14, exceptie: schema e-Transport primeste cantitatea, greutatea si valoarea cu cel mult doua zecimale
    private static string Amount(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero).ToString("0.##", CultureInfo.InvariantCulture);

    private static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Missing(List<string> errors, string error)
    {
        errors.Add(error);
        return "-";
    }

    private static ErpException Invalid(string message) => new(ErpErrorKind.Validation, ETransportRules.IncompleteCode, message);
}
