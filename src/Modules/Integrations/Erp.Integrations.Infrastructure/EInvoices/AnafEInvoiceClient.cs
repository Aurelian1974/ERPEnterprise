using System.Globalization;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Erp.Core.Contracts;
using Erp.Integrations.Application;
using Erp.Integrations.Domain;
using Erp.Integrations.Infrastructure.Anaf;

namespace Erp.Integrations.Infrastructure.EInvoices;

/// <summary>Raspunsul la incarcare: indexul sau erorile (XML nepreluat, ExecutionStatus 1).</summary>
public sealed record AnafUploadResponse(long? UploadIndex, IReadOnlyList<string> Errors);

/// <summary>Raspunsul stareMesaj: starea (ok, nok, in prelucrare, XML cu erori nepreluat de sistem), id-ul de descarcare sau erorile cererii.</summary>
public sealed record AnafStatusResponse(string? State, long? DownloadId, IReadOnlyList<string> Errors)
{
    public bool IsOk => string.Equals(State, "ok", StringComparison.OrdinalIgnoreCase);

    public bool IsNok => string.Equals(State, "nok", StringComparison.OrdinalIgnoreCase);

    public bool IsPending => string.Equals(State, "in prelucrare", StringComparison.OrdinalIgnoreCase);

    /// <summary>„XML cu erori nepreluat de sistem”: respins fara fisier de descarcat.</summary>
    public bool IsNotTaken => State is not null && State.StartsWith("XML cu erori", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Un mesaj din listaMesajePaginatieFactura.</summary>
public sealed record AnafListedMessage(long Id, string Type, long? UploadIndex, string? Cif, string? IssuerCif, string? BuyerCif, DateTime? CreatedAtAnaf,
    string? Details);

/// <summary>O pagina din lista de mesaje.</summary>
public sealed record AnafMessagePage(IReadOnlyList<AnafListedMessage> Messages, int TotalPages);

/// <summary>
/// Serviciile REST e-Factura (02.14, 4.3; ghidul API e-Factura, 9.1) prin clientul API comun (limita, token, jurnal): upload/uploadb2c, stareMesaj,
/// descarcare, listaMesajePaginatieFactura.
/// </summary>
public sealed class AnafEInvoiceClient(AnafApiClient api)
{
    public const string Service = "EFACTURA";

    private static readonly TimeZoneInfo Romania = TimeZoneInfo.FindSystemTimeZoneById("Europe/Bucharest");

    /// <summary>Incarca XML-ul; nu se reia singura dupa un timeout (55104, rezultat necunoscut).</summary>
    public async Task<AnafUploadResponse> UploadAsync(int connectionId, string endpoint, string xml, CancellationToken ct)
    {
        using var response = await api.SendAsync(connectionId, Service, root => new HttpRequestMessage(HttpMethod.Post, new Uri(root, endpoint))
        {
            Content = new StringContent(xml, Encoding.UTF8, new MediaTypeHeaderValue("text/plain")),
        }, null, ct, repeatable: false).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var header = TryXml(body);
        if (header is null)
        {
            throw Unexpected("încărcare", (int)response.StatusCode);
        }

        var index = Attribute(header, "index_incarcare");
        var errors = Errors(header);
        if (index is not null && long.TryParse(index, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
        {
            return new AnafUploadResponse(value, []);
        }

        return new AnafUploadResponse(null, errors.Count > 0 ? errors : [$"ANAF nu a preluat fișierul (HTTP {(int)response.StatusCode})."]);
    }

    public async Task<AnafStatusResponse> StatusAsync(int connectionId, long uploadIndex, CancellationToken ct)
    {
        using var response = await api.SendAsync(connectionId, Service,
            root => new HttpRequestMessage(HttpMethod.Get, new Uri(root, $"FCTEL/rest/stareMesaj?id_incarcare={uploadIndex}")), null, ct).ConfigureAwait(false);
        var header = TryXml(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false)) ?? throw Unexpected("stare", (int)response.StatusCode);
        var download = Attribute(header, "id_descarcare");
        return new AnafStatusResponse(Attribute(header, "stare"),
            long.TryParse(download, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null, Errors(header));
    }

    /// <summary>Arhiva raspunsului (factura si semnatura MF, sau erorile); un raspuns care nu e ZIP (JSON cu eroare) se raporteaza.</summary>
    public async Task<byte[]> DownloadAsync(int connectionId, long downloadId, CancellationToken ct)
    {
        using var response = await api.SendAsync(connectionId, Service,
            root => new HttpRequestMessage(HttpMethod.Get, new Uri(root, $"FCTEL/rest/descarcare?id={downloadId}")), AnafApiClient.DownloadTimeout, ct)
            .ConfigureAwait(false);
        var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode || bytes.Length < 4 || bytes[0] != 'P' || bytes[1] != 'K')
        {
            throw Unexpected("descărcare", (int)response.StatusCode);
        }

        return bytes;
    }

    /// <summary>Mesajele CIF-ului intre doua momente (filtru T, E, P sau R; null = toate), pagina data (de la 1).</summary>
    public async Task<AnafMessagePage> ListAsync(int connectionId, string cif, DateTime fromUtc, DateTime toUtc, string? filter, int page, CancellationToken ct)
    {
        var query = $"FCTEL/rest/listaMesajePaginatieFactura?startTime={Millis(fromUtc)}&endTime={Millis(toUtc)}&cif={cif}&pagina={page}"
            + (filter is null ? string.Empty : $"&filtru={filter}");
        using var response = await api.SendAsync(connectionId, Service, root => new HttpRequestMessage(HttpMethod.Get, new Uri(root, query)), null, ct)
            .ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ParseList(body, (int)response.StatusCode);
    }

    /// <summary>Mesajele de eroare din ZIP-ul unui raspuns nok (atributele errorMessage ale fisierului XML de erori).</summary>
    public static IReadOnlyList<string> ErrorsFromZip(byte[] zip)
    {
        ArgumentNullException.ThrowIfNull(zip);
        using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        var messages = new List<string>();
        foreach (var entry in archive.Entries.Where(e => e.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
            && !e.Name.StartsWith("semnatura", StringComparison.OrdinalIgnoreCase)))
        {
            using var stream = entry.Open();
            try
            {
                var doc = XDocument.Load(stream);
                messages.AddRange(doc.Descendants().Select(e => (string?)e.Attribute("errorMessage")).Where(m => !string.IsNullOrWhiteSpace(m))
                    .Select(m => m!.Trim()));
            }
            catch (System.Xml.XmlException)
            {
                // Un fisier care nu e XML nu aduce mesaje.
            }
        }

        return messages;
    }

    internal static AnafMessagePage ParseList(string body, int statusCode)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            throw Unexpected("listă mesaje", statusCode);
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (!root.TryGetProperty("mesaje", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                // „Nu exista mesaje in intervalul selectat” vine ca eroare; orice alta eroare se raporteaza.
                var error = root.TryGetProperty("eroare", out var e) ? e.GetString() : null;
                if (error is not null && error.StartsWith("Nu exista mesaje", StringComparison.OrdinalIgnoreCase))
                {
                    return new AnafMessagePage([], 0);
                }

                throw new ErpException(ErpErrorKind.Unavailable, IntegrationsErrors.AnafUnavailable,
                    "Lista de mesaje SPV nu poate fi citită" + (error is null ? "." : $": {error}"));
            }

            var messages = new List<AnafListedMessage>();
            foreach (var m in list.EnumerateArray())
            {
                if (!long.TryParse(Text(m, "id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                {
                    continue;
                }

                // CIF-urile vin ca proprietati; altfel se citesc din „detalii” (… cif_emitent=… pentru cif_beneficiar=…).
                var details = Text(m, "detalii");
                messages.Add(new AnafListedMessage(id, Text(m, "tip") ?? string.Empty,
                    long.TryParse(Text(m, "id_solicitare"), NumberStyles.None, CultureInfo.InvariantCulture, out var index) ? index : null,
                    Text(m, "cif"), Text(m, "cif_emitent") ?? FromDetails(details, "cif_emitent"), Text(m, "cif_beneficiar") ?? FromDetails(details, "cif_beneficiar"),
                    AnafEInvoiceRules.ParseAnafTime(Text(m, "data_creare"), Romania), details));
            }

            var pages = root.TryGetProperty("numar_total_pagini", out var p) && p.TryGetInt32(out var n) ? n : 1;
            return new AnafMessagePage(messages, pages);
        }
    }

    /// <summary>Tipul din lista: T trimisa, E erori, P primita, R mesaj cumparator.</summary>
    public static char? KindOf(string type) => type.ToUpperInvariant() switch
    {
        "FACTURA TRIMISA" => 'T',
        "ERORI FACTURA" => 'E',
        "FACTURA PRIMITA" => 'P',
        var t when t.StartsWith("MESAJ CUMPARATOR", StringComparison.Ordinal) => 'R',
        _ => null,
    };

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) ? v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            _ => null,
        } : null;

    private static string? FromDetails(string? details, string key)
    {
        if (details is null)
        {
            return null;
        }

        var at = details.IndexOf(key + "=", StringComparison.OrdinalIgnoreCase);
        if (at < 0)
        {
            return null;
        }

        var value = string.Concat(details[(at + key.Length + 1)..].TakeWhile(char.IsAsciiLetterOrDigit));
        return value.Length == 0 ? null : value;
    }

    private static long Millis(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

    private static XElement? TryXml(string body)
    {
        try
        {
            return XDocument.Parse(body).Root;
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }

    private static string? Attribute(XElement element, string name) =>
        element.Attributes().FirstOrDefault(a => string.Equals(a.Name.LocalName, name, StringComparison.OrdinalIgnoreCase))?.Value;

    private static List<string> Errors(XElement header) =>
        [.. header.DescendantsAndSelf().Select(e => Attribute(e, "errorMessage")).Where(m => !string.IsNullOrWhiteSpace(m)).Select(m => m!.Trim())];

    private static ErpException Unexpected(string call, int statusCode) =>
        new(ErpErrorKind.Unavailable, IntegrationsErrors.AnafUnavailable, $"Răspuns ANAF neașteptat la {call} (HTTP {statusCode}). Cererea se reia automat.");
}
