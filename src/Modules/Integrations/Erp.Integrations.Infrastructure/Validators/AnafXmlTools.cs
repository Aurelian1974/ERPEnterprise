using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Integrations.Application;
using Erp.Integrations.Contracts;
using Erp.Integrations.Infrastructure.Anaf;
using Microsoft.Extensions.Logging;

namespace Erp.Integrations.Infrastructure.Validators;

/// <summary>
/// Validarea si PDF-ul e-Factura prin serviciile publice ANAF (02.14, 4.5; 9.1): <c>prod/FCTEL/rest/validare/FACT1|FCN</c> si
/// <c>prod/FCTEL/rest/transformare/FACT1|FCN[/DA]</c> pe webservicesp.anaf.ro, fara autentificare, <c>Content-Type: text/plain</c>. Sincron, fara
/// tranzactie; un raspuns neasteptat sau un timeout e „ANAF indisponibil” (503), nu o factura invalida.
/// </summary>
public sealed class AnafXmlTools(AnafHttp http, AnafOptions options, ILogger<AnafXmlTools> log) : IEInvoiceXmlTools
{
    /// <summary>Timpul maxim al unui apel (validarea si PDF-ul unei facturi mari).</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    public async Task<EInvoiceValidation> ValidateAsync(EInvoiceStandard standard, string xml, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(xml);
        using var response = await SendAsync($"prod/FCTEL/rest/validare/{Code(standard)}", xml, ct).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ParseValidation(body, (int)response.StatusCode);
    }

    public async Task<byte[]> ToPdfAsync(EInvoiceStandard standard, string xml, bool validate, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(xml);
        using var response = await SendAsync($"prod/FCTEL/rest/transformare/{Code(standard)}" + (validate ? string.Empty : "/DA"), xml, ct).ConfigureAwait(false);
        var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        if (response.IsSuccessStatusCode && bytes.Length > 4 && bytes.AsSpan(0, 5).SequenceEqual("%PDF-"u8))
        {
            return bytes;
        }

        // Un XML cu erori vine ca JSON „nok” cu mesajele; altfel raspunsul e neasteptat.
        var validation = ParseValidation(Encoding.UTF8.GetString(bytes), (int)response.StatusCode);
        throw new ErpException(ErpErrorKind.Validation, IntegrationsErrors.EInvoiceInvalid,
            "ANAF nu a creat PDF-ul: XML-ul are erori. " + string.Join(" ", validation.Messages));
    }

    /// <summary>Raspunsul validarii: <c>{"stare":"ok"}</c> sau <c>{"stare":"nok","Messages":[{"message":"…"}]}</c>.</summary>
    internal static EInvoiceValidation ParseValidation(string body, int statusCode)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var state = root.TryGetProperty("stare", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
            var messages = new List<string>();
            if (root.TryGetProperty("Messages", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                messages.AddRange(list.EnumerateArray()
                    .Select(m => m.ValueKind == JsonValueKind.Object && m.TryGetProperty("message", out var t) ? t.GetString() : m.ValueKind == JsonValueKind.String ? m.GetString() : null)
                    .Where(m => !string.IsNullOrWhiteSpace(m)).Select(m => m!.Trim()));
            }

            if (string.Equals(state, "ok", StringComparison.OrdinalIgnoreCase))
            {
                return new EInvoiceValidation(true, messages);
            }

            if (string.Equals(state, "nok", StringComparison.OrdinalIgnoreCase))
            {
                return new EInvoiceValidation(false, messages.Count > 0 ? messages : ["ANAF a respins XML-ul fără mesaje de eroare."]);
            }
        }
        catch (JsonException)
        {
            // Se raporteaza mai jos.
        }

        throw new ErpException(ErpErrorKind.Unavailable, IntegrationsErrors.AnafUnavailable,
            $"Răspuns ANAF neașteptat la validarea XML-ului (HTTP {statusCode}). Reîncercați mai târziu.");
    }

    private async Task<HttpResponseMessage> SendAsync(string path, string xml, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(options.PublicServicesBaseUrl, path))
        {
            Content = new StringContent(xml, Encoding.UTF8, new MediaTypeHeaderValue("text/plain")),
        };
        try
        {
            return await http.Client.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            log.LogWarning(ex, "Serviciul public ANAF {Path} nu a răspuns.", path);
            throw new ErpException(ErpErrorKind.Unavailable, IntegrationsErrors.AnafUnavailable,
                "Serviciul ANAF de validare nu răspunde. Reîncercați mai târziu.");
        }
    }

    private static string Code(EInvoiceStandard standard) => standard switch
    {
        EInvoiceStandard.Fact1 => "FACT1",
        EInvoiceStandard.Fcn => "FCN",
        _ => throw new ArgumentOutOfRangeException(nameof(standard)),
    };
}
