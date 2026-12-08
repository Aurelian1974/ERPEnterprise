using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Integrations.Application;
using Erp.Integrations.Infrastructure.Anaf;

namespace Erp.Integrations.Infrastructure.ETransport;

/// <summary>Raspunsul la incarcarea e-Transport: indexul si UIT-ul (ExecutionStatus 0) sau erorile.</summary>
public sealed record ETransportUploadResponse(long? UploadIndex, string? Uit, IReadOnlyList<string> Errors);

/// <summary>Raspunsul stareMesaj e-Transport: ok, nok, in prelucrare sau XML nepreluat, cu erorile.</summary>
public sealed record ETransportStatusResponse(string? State, IReadOnlyList<string> Errors)
{
    public bool IsOk => string.Equals(State, "ok", StringComparison.OrdinalIgnoreCase);

    public bool IsNok => string.Equals(State, "nok", StringComparison.OrdinalIgnoreCase);

    public bool IsNotTaken => State is not null && State.StartsWith("XML cu erori", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Serviciile REST RO e-Transport (02.14, 4.7; „Serviciile Etransport”, 9.1) prin clientul API comun (limita, token, jurnal): upload/ETRANSP/{cif}/2 cu
/// XML-ul v2 (application/xml) si stareMesaj/{index}; raspunsurile sunt JSON.
/// </summary>
public sealed class AnafETransportClient(AnafApiClient api)
{
    public const string Service = "ETRANSPORT";

    /// <summary>Incarca declaratia; nu se reia singura dupa un timeout (55104, rezultat necunoscut).</summary>
    public async Task<ETransportUploadResponse> UploadAsync(int connectionId, string endpoint, string xml, CancellationToken ct)
    {
        using var response = await api.SendAsync(connectionId, Service, root => new HttpRequestMessage(HttpMethod.Post, new Uri(root, endpoint))
        {
            Content = new StringContent(xml, Encoding.UTF8, new MediaTypeHeaderValue("application/xml")),
        }, null, ct, repeatable: false).ConfigureAwait(false);
        var json = Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false)) ?? throw Unexpected("încărcare e-Transport", (int)response.StatusCode);
        using (json)
        {
            var root = json.RootElement;
            var index = Long(root, "index_incarcare");
            if (Long(root, "ExecutionStatus") == 0 && index is not null)
            {
                return new ETransportUploadResponse(index, Text(root, "UIT"), []);
            }

            var errors = Errors(root);
            return new ETransportUploadResponse(null, null,
                errors.Count > 0 ? errors : [$"ANAF nu a preluat declarația e-Transport (HTTP {(int)response.StatusCode})."]);
        }
    }

    public async Task<ETransportStatusResponse> StatusAsync(int connectionId, long uploadIndex, CancellationToken ct)
    {
        using var response = await api.SendAsync(connectionId, Service,
            root => new HttpRequestMessage(HttpMethod.Get, new Uri(root, $"ETRANSPORT/ws/v1/stareMesaj/{uploadIndex.ToString(CultureInfo.InvariantCulture)}")),
            null, ct).ConfigureAwait(false);
        var json = Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false)) ?? throw Unexpected("stare e-Transport", (int)response.StatusCode);
        using (json)
        {
            return new ETransportStatusResponse(Text(json.RootElement, "stare"), Errors(json.RootElement));
        }
    }

    internal static JsonDocument? Parse(string body)
    {
        try
        {
            var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                return doc;
            }

            doc.Dispose();
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonElement? Property(JsonElement e, string name)
    {
        foreach (var p in e.EnumerateObject())
        {
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return p.Value;
            }
        }

        return null;
    }

    private static string? Text(JsonElement e, string name) => Property(e, name) is { } v
        ? v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.GetRawText(), _ => null }
        : null;

    private static long? Long(JsonElement e, string name) =>
        long.TryParse(Text(e, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static List<string> Errors(JsonElement e)
    {
        var result = new List<string>();
        if (Property(e, "Errors") is { ValueKind: JsonValueKind.Array } list)
        {
            result.AddRange(list.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Object ? Text(x, "errorMessage") : x.GetString())
                .Where(m => !string.IsNullOrWhiteSpace(m)).Select(m => m!.Trim()));
        }

        if (Text(e, "error") is { Length: > 0 } single)
        {
            result.Add(single.Trim());
        }

        return result;
    }

    private static ErpException Unexpected(string call, int statusCode) =>
        new(ErpErrorKind.Unavailable, IntegrationsErrors.AnafUnavailable, $"Răspuns ANAF neașteptat la {call} (HTTP {statusCode}). Cererea se reia automat.");
}
