using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using Erp.Core.Contracts;
using Erp.Integrations.Application;
using Erp.Integrations.Application.Connections;
using Erp.Integrations.Application.Settings;
using Erp.Integrations.Domain;
using Microsoft.Extensions.Configuration;

namespace Erp.Integrations.Infrastructure.Anaf;

/// <summary>
/// Adresele de baza ale serviciilor ANAF (02.14, regula 6, 9.1), configurabile pentru simulator (build/e2e-sim/anaf) si validate la pornire:
/// adrese absolute, https (http doar pe localhost, pentru simulator), terminate cu „/”. Sectiunea „Integrations:Anaf”.
/// </summary>
public sealed record AnafOptions(Uri OAuthBaseUrl, Uri ApiBaseUrl, Uri PublicServicesBaseUrl)
{
    public const string Section = "Integrations:Anaf";

    public static AnafOptions Default { get; } = new(new Uri("https://logincert.anaf.ro/anaf-oauth2/v1/"), new Uri("https://api.anaf.ro/"),
        new Uri("https://webservicesp.anaf.ro/"));

    public static AnafOptions FromConfiguration(IConfiguration? configuration)
    {
        var section = configuration?.GetSection(Section);
        var options = new AnafOptions(
            Read(section?["OAuthBaseUrl"], Default.OAuthBaseUrl, "OAuthBaseUrl"),
            Read(section?["ApiBaseUrl"], Default.ApiBaseUrl, "ApiBaseUrl"),
            Read(section?["PublicServicesBaseUrl"], Default.PublicServicesBaseUrl, "PublicServicesBaseUrl"));
        return options;
    }

    /// <summary>Adresa API-ului pentru mediul conexiunii: /test/ sau /prod/ (9.1).</summary>
    public Uri ApiFor(AnafEnvironment environment) => new(ApiBaseUrl, environment == AnafEnvironment.Production ? "prod/" : "test/");

    internal static Uri Read(string? value, Uri fallback, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || !uri.AbsolutePath.EndsWith('/')
            || (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
        {
            throw new InvalidOperationException(
                $"{Section}:{name} trebuie să fie o adresă https absolută terminată cu „/” (http doar pe localhost, pentru simulator).");
        }

        return uri;
    }
}

/// <summary>Handler-ul HTTP al clientului ANAF; testele il inlocuiesc cu un handler de test.</summary>
public sealed record AnafHttpHandler(HttpMessageHandler Handler);

/// <summary>Un singur HttpClient al instalarii pentru ANAF (singleton); timeout-ul e pe apel (4.2), nu pe client.</summary>
public sealed class AnafHttp(AnafHttpHandler handler)
{
    public HttpClient Client { get; } = new(handler.Handler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
}

/// <summary>
/// Limita de apeluri comuna instalarii (4.2, decizia 10): apelurile se distribuie uniform, cel mult CallsPerMinute pe minut, iar un 429 cu
/// Retry-After opreste toate apelurile pana la momentul cerut de ANAF. Delay e inlocuibil in teste.
/// </summary>
public sealed class AnafRateLimiter(TimeProvider clock)
{
    private readonly Lock sync = new();
    private DateTimeOffset next = DateTimeOffset.MinValue;

    public Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = (delay, ct) => Task.Delay(delay, clock, ct);

    public async Task WaitAsync(int callsPerMinute, CancellationToken ct)
    {
        TimeSpan wait;
        lock (sync)
        {
            var now = clock.GetUtcNow();
            var slot = next > now ? next : now;
            next = slot + TimeSpan.FromMinutes(1) / Math.Clamp(callsPerMinute, 1, 1000);
            wait = slot - now;
        }

        if (wait > TimeSpan.Zero)
        {
            await Delay(wait, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Niciun apel pana la momentul dat (Retry-After la 429).</summary>
    public void PauseUntil(DateTimeOffset until)
    {
        lock (sync)
        {
            if (until > next)
            {
                next = until;
            }
        }
    }
}

/// <summary>Jurnalul apelurilor catre ANAF (intg.AnafCallLog, 4.2): fara token-uri, corpuri si parametri.</summary>
public interface IAnafCallLog
{
    Task AddAsync(AnafCallRecord call, CancellationToken ct);
}

public sealed record AnafCallRecord(DateTime At, int? ConnectionId, string Service, string Method, string Path, int? StatusCode, int DurationMs, Guid? CorrelationId,
    string? Error);

/// <summary>Reimprospatarea token-urilor unei conexiuni (4.1 pasul 4), folosita de clientul API la 401/403 si de jobul zilnic.</summary>
public interface IAnafTokenRefresher
{
    /// <summary>False daca conexiunea nu are token de reimprospatare; refuzul ANAF: 55003.</summary>
    Task<bool> RefreshAsync(int connectionId, CancellationToken ct);
}

/// <summary>Reimprospatarea prin serverul OAuth si salvarea prin comanda StoreAnafTokens (tranzactia si auditul ei), in afara oricarei alte tranzactii.</summary>
public sealed class AnafTokenRefresher(IAnafConnectionStore store, IAnafOAuthClient oauth, MediatR.ISender sender) : IAnafTokenRefresher
{
    public async Task<bool> RefreshAsync(int connectionId, CancellationToken ct)
    {
        var credentials = await store.GetCredentialsAsync(connectionId, ct).ConfigureAwait(false);
        if (credentials?.RefreshToken is null || credentials.Status == AnafConnectionStatus.Disabled)
        {
            return false;
        }

        var tokens = await oauth.RefreshAsync(credentials, ct).ConfigureAwait(false);
        await sender.Send(new StoreAnafTokens(connectionId, tokens, Authorization: false), ct).ConfigureAwait(false);
        return true;
    }
}

/// <summary>
/// Clientul API-ului ANAF (4.2): limita comuna, timeout pe apel (30 s; descarcarile 120 s), reincercari doar pentru erorile tranzitorii (retea, 5xx, 429 cu
/// Retry-After), jurnal pentru fiecare apel. La 401/403 o singura reimprospatare a token-ului si reluarea apelului, apoi 55004 (I1-A3). Nu se apeleaza in
/// tranzactii de business (regula 3).
/// </summary>
public sealed class AnafApiClient(AnafHttp http, AnafOptions options, AnafRateLimiter limiter, IAnafConnectionStore connections,
    IIntegrationSettingsStore settings, IAnafTokenRefresher refresher, IAnafCallLog log, ICurrentContext context, TimeProvider clock)
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    public static readonly TimeSpan DownloadTimeout = TimeSpan.FromSeconds(120);

    /// <summary>Cate reincercari pentru erorile tranzitorii, dupa primul apel.</summary>
    public const int TransientRetries = 3;

    /// <summary>
    /// Trimite cererea creata de <paramref name="createRequest"/> pe adresa API a mediului conexiunii (/test/ sau /prod/). Raspunsurile 2xx si 4xx (in afara
    /// de 401, 403 si 429) se intorc apelantului; 55004 daca token-ul e refuzat si dupa reimprospatare, 55009 daca ANAF nu raspunde. O cerere care nu se
    /// poate repeta fara efect dublu (<paramref name="repeatable"/> false: incarcarea) se reia doar cand sigur n-a ajuns la ANAF (conexiune refuzata, 429,
    /// 401/403); dupa un timeout sau un 5xx, 55104 (rezultat necunoscut).
    /// </summary>
    public async Task<HttpResponseMessage> SendAsync(int connectionId, string service, Func<Uri, HttpRequestMessage> createRequest, TimeSpan? timeout,
        CancellationToken ct, bool repeatable = true)
    {
        ArgumentNullException.ThrowIfNull(createRequest);
        var credentials = await Credentials(connectionId, ct).ConfigureAwait(false);
        var callsPerMinute = (await settings.GetAsync(ct).ConfigureAwait(false)).CallsPerMinute;
        var refreshed = false;
        var transient = 0;
        while (true)
        {
            await limiter.WaitAsync(callsPerMinute, ct).ConfigureAwait(false);
            using var request = createRequest(options.ApiFor(credentials.Environment));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credentials.AccessToken);
            var (response, error) = await SendLogged(connectionId, service, request, timeout ?? DefaultTimeout, ct).ConfigureAwait(false);
            if (!repeatable && (response is null ? error is not (nameof(HttpRequestError.ConnectionError) or nameof(HttpRequestError.NameResolutionError))
                : (int)response.StatusCode >= 500))
            {
                response?.Dispose();
                throw new ErpException(ErpErrorKind.Unavailable, IntegrationsErrors.AnafOutcomeUnknown,
                    "ANAF nu a confirmat primirea" + (error is null ? "." : $" ({error}).") + " Înainte de reîncărcare se verifică lista de mesaje SPV.");
            }

            if (response is null || (int)response.StatusCode >= 500 || response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var retryAfter = response is null ? (TimeSpan?)null : RetryAfter(response);
                response?.Dispose();
                if (++transient > TransientRetries)
                {
                    throw Unavailable(error);
                }

                if (retryAfter is { } pause)
                {
                    limiter.PauseUntil(clock.GetUtcNow() + pause);
                }
                else
                {
                    await limiter.Delay(TimeSpan.FromSeconds(Math.Pow(2, transient - 1)), ct).ConfigureAwait(false);
                }

                continue;
            }

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                response.Dispose();
                if (refreshed || !await TryRefresh(connectionId, ct).ConfigureAwait(false))
                {
                    throw new ErpException(ErpErrorKind.Conflict, IntegrationsErrors.ConnectionExpired,
                        "ANAF refuză token-ul conexiunii; reautorizați aplicația din Configurare › Integrări ANAF.");
                }

                refreshed = true;
                credentials = await Credentials(connectionId, ct).ConfigureAwait(false);
                continue;
            }

            return response;
        }
    }

    /// <summary>Clientul OAuth foloseste acelasi transport si jurnal, fara limita api.anaf.ro si fara token.</summary>
    internal static async Task<(HttpResponseMessage? Response, string? Error)> SendLogged(HttpClient client, IAnafCallLog log, TimeProvider clock, Guid? correlationId,
        int? connectionId, string service, HttpRequestMessage request, TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        var started = Stopwatch.GetTimestamp();
        HttpResponseMessage? response = null;
        string? error = null;
        try
        {
            response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            error = ex.HttpRequestError.ToString();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            error = "Timeout";
        }

        var duration = (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        await log.AddAsync(new AnafCallRecord(clock.GetUtcNow().UtcDateTime, connectionId, service, request.Method.Method,
            request.RequestUri?.AbsolutePath ?? string.Empty, response is null ? null : (int)response.StatusCode, duration, correlationId, error), ct).ConfigureAwait(false);
        return (response, error);
    }

    internal static ErpException Unavailable(string? error) =>
        new(ErpErrorKind.Unavailable, IntegrationsErrors.AnafUnavailable,
            "Serviciul ANAF nu răspunde" + (error is null ? "." : $" ({error}).") + " Cererea se reia automat.");

    private Task<(HttpResponseMessage? Response, string? Error)> SendLogged(int connectionId, string service, HttpRequestMessage request, TimeSpan timeout,
        CancellationToken ct) => SendLogged(http.Client, log, clock, context.CorrelationId, connectionId, service, request, timeout, ct);

    private async Task<AnafCredentials> Credentials(int connectionId, CancellationToken ct)
    {
        var credentials = await connections.GetCredentialsAsync(connectionId, ct).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, IntegrationsErrors.ConnectionNotFound, "Conexiunea ANAF nu există.");
        if (!AnafTokenRules.CanCall(credentials.Status) || credentials.AccessToken is null)
        {
            throw new ErpException(ErpErrorKind.Conflict, IntegrationsErrors.ConnectionExpired,
                "Conexiunea ANAF a expirat sau nu este autorizată; reautorizați aplicația din Configurare › Integrări ANAF.");
        }

        return credentials;
    }

    private async Task<bool> TryRefresh(int connectionId, CancellationToken ct)
    {
        try
        {
            return await refresher.RefreshAsync(connectionId, ct).ConfigureAwait(false);
        }
        catch (ErpException ex) when (ex.Code == IntegrationsErrors.OAuthRefused)
        {
            return false;
        }
    }

    /// <summary>Retry-After ca numar de secunde sau data HTTP; fara antet, 60 de secunde (fereastra limitei ANAF).</summary>
    internal TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        if (response.StatusCode != HttpStatusCode.TooManyRequests)
        {
            return null;
        }

        var header = response.Headers.RetryAfter;
        if (header?.Delta is { } delta)
        {
            return delta;
        }

        if (header?.Date is { } date)
        {
            var wait = date - clock.GetUtcNow();
            return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
        }

        return response.Headers.TryGetValues("Retry-After", out var values)
            && int.TryParse(values.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
            ? TimeSpan.FromSeconds(seconds)
            : TimeSpan.FromSeconds(60);
    }
}
