using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Integrations.Application;
using Erp.Integrations.Application.Connections;
using Erp.Integrations.Domain;

namespace Erp.Integrations.Infrastructure.Anaf;

/// <summary>
/// Serverul OAuth ANAF (02.14, 4.1, 9.1): authorize cu token_content_type=jwt, schimbul codului si reimprospatarea pe /token, autentificarea clientului
/// Basic, corp x-www-form-urlencoded. Token-ul de acces dureaza cat spune expires_in (implicit 90 de zile), refresh-ul 365 de zile; daca ANAF nu trimite
/// un refresh nou la reimprospatare, ramane cel vechi.
/// </summary>
public sealed class AnafOAuthClient(AnafHttp http, AnafOptions options, IAnafCallLog log, ICurrentContext context, TimeProvider clock) : IAnafOAuthClient
{
    private const string Service = "OAUTH";

    public Uri AuthorizeUrl(AnafCredentials credentials, string state)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        var query = string.Join('&',
            "response_type=code",
            "client_id=" + Uri.EscapeDataString(credentials.ClientId),
            "redirect_uri=" + Uri.EscapeDataString(credentials.RedirectUri),
            "token_content_type=jwt",
            "state=" + Uri.EscapeDataString(state));
        return new Uri(options.OAuthBaseUrl, "authorize?" + query);
    }

    public Task<AnafTokenSet> ExchangeCodeAsync(AnafCredentials credentials, string code, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        return TokenAsync(credentials, [
            new("grant_type", "authorization_code"), new("code", code), new("redirect_uri", credentials.RedirectUri), new("token_content_type", "jwt")], ct);
    }

    public Task<AnafTokenSet> RefreshAsync(AnafCredentials credentials, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        if (credentials.RefreshToken is null)
        {
            throw Refused("conexiunea nu are token de reîmprospătare");
        }

        return TokenAsync(credentials, [
            new("grant_type", "refresh_token"), new("refresh_token", credentials.RefreshToken), new("token_content_type", "jwt")], ct);
    }

    private async Task<AnafTokenSet> TokenAsync(AnafCredentials credentials, KeyValuePair<string, string>[] form, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(options.OAuthBaseUrl, "token")) { Content = new FormUrlEncodedContent(form) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes(credentials.ClientId + ":" + credentials.ClientSecret)));
        var (response, error) = await AnafApiClient.SendLogged(http.Client, log, clock, context.CorrelationId, credentials.Id, Service, request,
            AnafApiClient.DefaultTimeout, ct).ConfigureAwait(false);
        if (response is null)
        {
            throw AnafApiClient.Unavailable(error);
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if ((int)response.StatusCode >= 500)
            {
                throw AnafApiClient.Unavailable(((int)response.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            var json = Parse(body);
            if (!response.IsSuccessStatusCode || json is null || Text(json.Value, "access_token") is not { } access)
            {
                var reason = json is null ? null : Text(json.Value, "error_description") ?? Text(json.Value, "error");
                throw Refused(reason ?? $"răspuns {(int)response.StatusCode}");
            }

            var now = clock.GetUtcNow().UtcDateTime;
            var expiresIn = json.Value.TryGetProperty("expires_in", out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out var seconds) && seconds > 0
                ? TimeSpan.FromSeconds(seconds)
                : AnafTokenRules.DefaultAccessLifetime;
            var refresh = Text(json.Value, "refresh_token");
            return refresh is null && credentials.RefreshToken is not null && credentials.RefreshTokenExpiresAt is { } keep
                ? new AnafTokenSet(access, now + expiresIn, credentials.RefreshToken, keep, null)
                : new AnafTokenSet(access, now + expiresIn, refresh ?? throw Refused("ANAF nu a trimis token-ul de reîmprospătare"),
                    now + AnafTokenRules.RefreshLifetime, null);
        }
    }

    private static JsonElement? Parse(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement json, string name) =>
        json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;

    private static ErpException Refused(string reason) =>
        new(ErpErrorKind.Conflict, IntegrationsErrors.OAuthRefused, $"ANAF a refuzat autorizarea: {reason}.");
}
