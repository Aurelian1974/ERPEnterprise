using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Erp.Core.Contracts;

namespace Erp.Core.Infrastructure.Anaf;

/// <summary>
/// Verificarea VIES prin serviciul REST public al Comisiei Europene (check-vat-number), pana cand modulul Integrari (02.14) preia apelul pe acelasi port.
/// Raspunsul neasteptat sau lipsa raspunsului lasa verificarea nedecisa (IsValid null), cu motivul. Folosita de Achizitii (A6 4.1) si Vanzari (V5 3.4).
/// </summary>
public sealed class ViesRestClient(TimeProvider time) : IViesClient
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public async Task<ViesResult> CheckAsync(string countryCode, string vatNumber, CancellationToken ct)
    {
        var url = new Uri($"https://ec.europa.eu/taxation_customs/vies/rest-api/ms/{Uri.EscapeDataString(countryCode)}/vat/{Uri.EscapeDataString(vatNumber)}");
        var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        try
        {
            using var response = await Http.GetAsync(url, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new ViesResult(null, today, null, null, null, $"VIES a răspuns {(int)response.StatusCode}.");
            }

            var body = await response.Content.ReadFromJsonAsync<ViesResponse>(ct).ConfigureAwait(false);
            if (body?.IsValid is null)
            {
                return new ViesResult(null, today, null, null, null, body?.UserError ?? "Răspuns VIES necunoscut.");
            }

            var date = body.RequestDate is { } d && DateTime.TryParse(d, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
                ? DateOnly.FromDateTime(parsed) : today;
            return new ViesResult(body.IsValid, date, Clean(body.Name), Clean(body.Address), body.RequestIdentifier, null);
        }
        catch (HttpRequestException e)
        {
            return new ViesResult(null, today, null, null, null, "VIES nu răspunde: " + e.Message);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return new ViesResult(null, today, null, null, null, "VIES nu a răspuns în timp util.");
        }
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) || value.Trim() == "---" ? null : value.Trim();

    private sealed record ViesResponse(
        [property: JsonPropertyName("isValid")] bool? IsValid,
        [property: JsonPropertyName("requestDate")] string? RequestDate,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("address")] string? Address,
        [property: JsonPropertyName("requestIdentifier")] string? RequestIdentifier,
        [property: JsonPropertyName("userError")] string? UserError);
}
