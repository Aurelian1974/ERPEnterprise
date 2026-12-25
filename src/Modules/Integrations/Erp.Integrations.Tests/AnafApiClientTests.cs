using System.Net;
using Erp.Core.Contracts;
using Erp.Integrations.Application;
using Erp.Integrations.Application.Connections;
using Erp.Integrations.Application.Settings;
using Erp.Integrations.Domain;
using Erp.Integrations.Infrastructure;
using Erp.Integrations.Infrastructure.Anaf;

namespace Erp.Integrations.Tests;

/// <summary>Clientul API ANAF (02.14, 4.2): limita, Retry-After la 429, o singura reimprospatare la 403, jurnalul apelurilor.</summary>
public sealed class AnafApiClientTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly StubAnafHandler anaf = new();
    private readonly FakeConnections connections = new();
    private readonly FakeRefresher refresher;
    private readonly FakeCallLog log = new();
    private readonly AnafRateLimiter limiter = new(TimeProvider.System);
    private readonly List<TimeSpan> delays = [];

    public AnafApiClientTests()
    {
        refresher = new FakeRefresher(connections);
        limiter.Delay = (delay, _) =>
        {
            delays.Add(delay);
            return Task.CompletedTask;
        };
    }

    [Fact]
    [Trait("Criteriu", "02.14-I1-A3")]
    public async Task A_429_waits_for_retry_after_before_calling_again()
    {
        anaf.Respond(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new(TimeSpan.FromSeconds(7)) } })
            .Respond(_ => new HttpResponseMessage(HttpStatusCode.OK));

        using var response = await Client().SendAsync(1, "EFACTURA", api => new HttpRequestMessage(HttpMethod.Get, new Uri(api, "FCTEL/rest/stareMesaj?id_incarcare=5")),
            null, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, anaf.Requests.Count);
        Assert.All(anaf.Requests, r => Assert.Equal("https://api.anaf.ro/test/FCTEL/rest/stareMesaj?id_incarcare=5", r.Uri.AbsoluteUri));
        Assert.All(anaf.Requests, r => Assert.Equal("Bearer ACCESS-1", r.Authorization));
        // A doua cerere asteapta pauza ceruta de ANAF (rotunjita la intervalul limitei).
        Assert.Contains(delays, d => d > TimeSpan.FromSeconds(6.5) && d <= TimeSpan.FromSeconds(7));
        // Jurnalul: ambele apeluri, calea fara parametri si fara token.
        Assert.Equal(new[] { (429, "/test/FCTEL/rest/stareMesaj"), (200, "/test/FCTEL/rest/stareMesaj") }, log.Calls.Select(c => (c.StatusCode ?? 0, c.Path)));
        Assert.Equal(0, refresher.Calls);
    }

    [Fact]
    [Trait("Criteriu", "02.14-I1-A3")]
    public async Task A_403_refreshes_the_token_once_then_fails_with_55004()
    {
        anaf.Respond(_ => new HttpResponseMessage(HttpStatusCode.Forbidden));

        var error = await Assert.ThrowsAsync<ErpException>(() => Client().SendAsync(1, "EFACTURA",
            api => new HttpRequestMessage(HttpMethod.Get, new Uri(api, "FCTEL/rest/listaMesajeFactura")), null, Ct));

        Assert.Equal(IntegrationsErrors.ConnectionExpired, error.Code);
        Assert.Equal(1, refresher.Calls);
        Assert.Equal(new[] { "Bearer ACCESS-1", "Bearer ACCESS-2" }, anaf.Requests.Select(r => r.Authorization));
    }

    [Fact]
    [Trait("Criteriu", "02.14-I1-A3")]
    public async Task After_the_refresh_the_call_is_resumed_with_the_new_token()
    {
        anaf.Respond(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized)).Respond(_ => new HttpResponseMessage(HttpStatusCode.OK));

        using var response = await Client().SendAsync(1, "EFACTURA", api => new HttpRequestMessage(HttpMethod.Get, new Uri(api, "FCTEL/rest/listaMesajeFactura")),
            null, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, refresher.Calls);
        Assert.Equal("Bearer ACCESS-2", anaf.Requests.Last().Authorization);
    }

    [Fact]
    public async Task Server_errors_are_retried_then_reported_as_unavailable_and_client_errors_are_returned()
    {
        anaf.Respond(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var error = await Assert.ThrowsAsync<ErpException>(() => Client().SendAsync(1, "EFACTURA",
            api => new HttpRequestMessage(HttpMethod.Get, new Uri(api, "FCTEL/rest/stareMesaj")), null, Ct));
        Assert.Equal((ErpErrorKind.Unavailable, IntegrationsErrors.AnafUnavailable), (error.Kind, error.Code));
        Assert.Equal(1 + AnafApiClient.TransientRetries, anaf.Requests.Count);

        var bad = new StubAnafHandler().Respond(_ => new HttpResponseMessage(HttpStatusCode.BadRequest));
        using var response = await Client(bad).SendAsync(1, "EFACTURA", api => new HttpRequestMessage(HttpMethod.Get, new Uri(api, "FCTEL/rest/stareMesaj")), null,
            Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Single(bad.Requests);
    }

    [Fact]
    public async Task An_expired_or_disabled_connection_is_not_called()
    {
        connections.Status = AnafConnectionStatus.Expired;
        Assert.Equal(IntegrationsErrors.ConnectionExpired, (await Assert.ThrowsAsync<ErpException>(() => Client().SendAsync(1, "EFACTURA",
            api => new HttpRequestMessage(HttpMethod.Get, new Uri(api, "x")), null, Ct))).Code);
        Assert.Empty(anaf.Requests);
    }

    [Fact]
    public async Task The_limit_spaces_calls_evenly_within_a_minute()
    {
        var spaced = new AnafRateLimiter(TimeProvider.System);
        var waits = new List<TimeSpan>();
        spaced.Delay = (delay, _) =>
        {
            waits.Add(delay);
            return Task.CompletedTask;
        };
        for (var i = 0; i < 4; i++)
        {
            await spaced.WaitAsync(60, Ct);
        }

        // 60 pe minut = cel putin o secunda intre apeluri; primul pleaca imediat.
        Assert.Equal(3, waits.Count);
        Assert.All(waits, w => Assert.InRange(w.TotalSeconds, 0.5, 3.0));
    }

    [Theory]
    [InlineData("https://api.anaf.ro/", true)]
    [InlineData("http://localhost:8095/anaf/", true)]
    [InlineData("http://anaf.exemplu.ro/", false)]
    [InlineData("https://api.anaf.ro/prod", false)]
    public void Base_addresses_must_be_https_or_the_local_simulator(string value, bool valid)
    {
        if (valid)
        {
            Assert.Equal(new Uri(value), AnafOptions.Read(value, AnafOptions.Default.ApiBaseUrl, "ApiBaseUrl"));
        }
        else
        {
            Assert.Throws<InvalidOperationException>(() => AnafOptions.Read(value, AnafOptions.Default.ApiBaseUrl, "ApiBaseUrl"));
        }
    }

    [Fact]
    public void Connection_status_follows_the_refresh_token_expiry()
    {
        var now = new DateTime(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);
        Assert.Equal(AnafConnectionStatus.Active, AnafTokenRules.StatusFor(now.AddDays(31), now, 30));
        Assert.Equal(AnafConnectionStatus.ExpiringSoon, AnafTokenRules.StatusFor(now.AddDays(29), now, 30));
        Assert.Equal(AnafConnectionStatus.Expired, AnafTokenRules.StatusFor(now, now, 30));
        Assert.True(AnafTokenRules.AccessNeedsRefresh(now.AddDays(13), now, 14));
        Assert.False(AnafTokenRules.AccessNeedsRefresh(now.AddDays(15), now, 14));
        Assert.True(AnafTokenRules.AccessNeedsRefresh(null, now, 14));
    }

    [Fact]
    [Trait("Criteriu", "SEC-01")]
    public async Task An_anaf_answer_with_a_dtd_is_an_unexpected_answer()
    {
        const string header = "<header index_incarcare=\"5\" stare=\"ok\"/>";
        anaf.Respond(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(header) })
            .Respond(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<!DOCTYPE header>" + header) });
        var client = new Erp.Integrations.Infrastructure.EInvoices.AnafEInvoiceClient(Client());

        Assert.Equal(5, (await client.UploadAsync(1, "FCTEL/rest/upload", "<Invoice/>", Ct)).UploadIndex);
        Assert.Equal(IntegrationsErrors.AnafUnavailable, (await Assert.ThrowsAsync<ErpException>(() => client.UploadAsync(1, "FCTEL/rest/upload", "<Invoice/>", Ct))).Code);
        Assert.Equal(IntegrationsErrors.AnafUnavailable, (await Assert.ThrowsAsync<ErpException>(() => client.StatusAsync(1, 5, Ct))).Code);
    }

    private AnafApiClient Client(StubAnafHandler? handler = null) =>
        new(new AnafHttp(new AnafHttpHandler(handler ?? anaf)), AnafOptions.Default, limiter, connections, new FakeSettings(), refresher, log, new FakeContext(),
            TimeProvider.System);

    private sealed class FakeConnections : IAnafConnectionStore
    {
        public string AccessToken { get; set; } = "ACCESS-1";

        public AnafConnectionStatus Status { get; set; } = AnafConnectionStatus.Active;

        public Task<AnafCredentials?> GetCredentialsAsync(int id, CancellationToken ct) =>
            Task.FromResult<AnafCredentials?>(new AnafCredentials(id, AnafEnvironment.Test, "client", "secret", "https://erp/callback", AccessToken,
                DateTime.UtcNow.AddDays(60), "REFRESH", DateTime.UtcNow.AddDays(300), Status));

        public Task<IReadOnlyList<AnafConnectionDto>> ListAsync(int? id, CancellationToken ct) => throw new NotSupportedException();

        public Task<int> SaveAsync(SaveAnafConnection connection, int userId, CancellationToken ct) => throw new NotSupportedException();

        public Task SetTokensAsync(int id, AnafTokenSet tokens, DateTime? authorizedAt, AnafConnectionStatus status, int userId, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task SetStatusAsync(int id, AnafConnectionStatus status, int userId, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<AnafConnectionDue>> DueAsync(CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class FakeRefresher(FakeConnections connections) : IAnafTokenRefresher
    {
        public int Calls { get; private set; }

        public Task<bool> RefreshAsync(int connectionId, CancellationToken ct)
        {
            Calls++;
            connections.AccessToken = "ACCESS-2";
            return Task.FromResult(true);
        }
    }

    private sealed class FakeSettings : IIntegrationSettingsStore
    {
        public Task<IntegrationSettingsDto> GetAsync(CancellationToken ct) =>
            Task.FromResult(new IntegrationSettingsDto(500, 14, 30, 24, null, null, 120, [1]));

        public Task SaveAsync(SaveIntegrationSettings settings, int userId, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class FakeCallLog : IAnafCallLog
    {
        public List<AnafCallRecord> Calls { get; } = [];

        public Task AddAsync(AnafCallRecord call, CancellationToken ct)
        {
            Calls.Add(call);
            return Task.CompletedTask;
        }
    }
}
