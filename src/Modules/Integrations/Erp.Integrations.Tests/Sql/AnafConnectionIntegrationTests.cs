using System.Text;
using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Integrations.Application;
using Erp.Integrations.Application.Companies;
using Erp.Integrations.Application.Connections;
using Erp.Integrations.Application.Settings;
using Erp.Integrations.Domain;
using Erp.Integrations.Infrastructure.Connections;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Erp.Integrations.Tests.Sql;

/// <summary>Conexiunea ANAF (02.14, I1): autorizarea OAuth, token-urile criptate, reimprospatarea si expirarea, firmele deservite, setarile.</summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class AnafConnectionIntegrationTests(IntegrationsDatabase database) : IntegrationsTestBase(database), IClassFixture<IntegrationsDatabase>
{
    private const string Callback = "https://erp.exemplu.ro/api/integrations/anaf/callback";

    [Fact]
    [Trait("Criteriu", "02.14-I1-A1")]
    public async Task Authorization_exchanges_the_code_for_encrypted_tokens_that_never_leave_the_server()
    {
        var connection = await Send(new SaveAnafConnection(null, "Autorizare " + Guid.NewGuid().ToString("N")[..6], AnafEnvironment.Test, "client-a1",
            "SECRET-A1", Callback, null));
        Assert.Equal(AnafConnectionStatus.Unauthorized, connection.Status);

        var start = await Send(new StartAnafAuthorization(connection.Id));
        var authorize = new Uri(start.AuthorizeUrl);
        Assert.Equal("https://logincert.anaf.ro/anaf-oauth2/v1/authorize", authorize.GetLeftPart(UriPartial.Path));
        var query = QueryOf(authorize);
        Assert.Equal("code", query["response_type"]);
        Assert.Equal("client-a1", query["client_id"]);
        Assert.Equal(Callback, query["redirect_uri"]);
        Assert.Equal("jwt", query["token_content_type"]);

        Anaf.RespondJson("""{"access_token":"ACCESS-A1","token_type":"Bearer","refresh_token":"REFRESH-A1","expires_in":7776000}""");
        var authorized = await Send(new CompleteAnafAuthorization("CODE-A1", query["state"]));

        Assert.Equal(AnafConnectionStatus.Active, authorized.Status);
        Assert.True(authorized.IsAuthorized);
        Assert.Equal("Ana Pop", authorized.AuthorizedByName);
        Assert.InRange(authorized.AccessTokenExpiresAt!.Value, DateTime.UtcNow.AddDays(89), DateTime.UtcNow.AddDays(91));
        Assert.InRange(authorized.RefreshTokenExpiresAt!.Value, DateTime.UtcNow.AddDays(364), DateTime.UtcNow.AddDays(366));

        // Schimbul codului (4.1 pasul 3): POST pe /token, Basic cu client id si secret, corp form cu codul si adresa de callback.
        var token = Assert.Single(Anaf.Requests);
        Assert.Equal(HttpMethod.Post, token.Method);
        Assert.Equal("https://logincert.anaf.ro/anaf-oauth2/v1/token", token.Uri.AbsoluteUri);
        Assert.Equal("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("client-a1:SECRET-A1")), token.Authorization);
        Assert.Contains("grant_type=authorization_code", token.Body, StringComparison.Ordinal);
        Assert.Contains("code=CODE-A1", token.Body, StringComparison.Ordinal);
        Assert.Contains("redirect_uri=" + Uri.EscapeDataString(Callback), token.Body, StringComparison.Ordinal);

        // Secretele sunt criptate in baza si nu apar in API, in audit sau in jurnalul apelurilor (regula 2).
        var stored = await Query<StoredSecrets>("""
            SELECT ClientSecretProtected, AccessTokenProtected, RefreshTokenProtected FROM intg.AnafConnection WHERE Id = @Id
            """, new { connection.Id });
        foreach (var (bytes, secret) in new[] { (stored.ClientSecretProtected, "SECRET-A1"), (stored.AccessTokenProtected, "ACCESS-A1"),
            (stored.RefreshTokenProtected, "REFRESH-A1") })
        {
            Assert.DoesNotContain(secret, Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
            Assert.DoesNotContain(secret, Encoding.Unicode.GetString(bytes), StringComparison.Ordinal);
        }

        var api = JsonSerializer.Serialize(await Send(new ListAnafConnections()));
        var audit = string.Join('\n', await QueryList<string>("""
            SELECT Action + N' ' + ISNULL(Changes, N'') FROM core.AuditEntry WHERE EntityType = N'Intg.AnafConnection' AND EntityId = @Id
            """, new { connection.Id }));
        var calls = string.Join('\n', await QueryList<string>("SELECT Service + ' ' + Method + ' ' + Path FROM intg.AnafCallLog WHERE ConnectionId = @Id",
            new { connection.Id }));
        Assert.Contains("Intg.AnafConnection.Tokens", audit, StringComparison.Ordinal);
        Assert.Equal("OAUTH POST /anaf-oauth2/v1/token", calls);
        foreach (var secret in new[] { "SECRET-A1", "ACCESS-A1", "REFRESH-A1", "CODE-A1" })
        {
            Assert.DoesNotContain(secret, api, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, audit, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, calls, StringComparison.Ordinal);
        }

        // Token-urile se citesc inapoi doar in server, pentru apelurile catre ANAF.
        await using var provider = Services(null, null);
        using var scope = provider.CreateScope();
        var credentials = await scope.ServiceProvider.GetRequiredService<IAnafConnectionStore>().GetCredentialsAsync(connection.Id, Ct);
        Assert.Equal(("SECRET-A1", "ACCESS-A1", "REFRESH-A1"), (credentials!.ClientSecret, credentials.AccessToken, credentials.RefreshToken));
        Assert.DoesNotContain("ACCESS-A1", credentials.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Criteriu", "02.14-I1-A1")]
    public async Task A_wrong_expired_or_foreign_state_is_refused_without_calling_anaf()
    {
        var connection = await Send(new SaveAnafConnection(null, "Stare " + Guid.NewGuid().ToString("N")[..6], AnafEnvironment.Test, "client-st", "SECRET-ST",
            Callback, null));
        var state = QueryOf(new Uri((await Send(new StartAnafAuthorization(connection.Id))).AuthorizeUrl))["state"];

        Assert.Equal(IntegrationsErrors.OAuthStateInvalid, (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new CompleteAnafAuthorization("CODE", state + "x")))).Code);
        Assert.Equal(IntegrationsErrors.OAuthStateInvalid, (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new CompleteAnafAuthorization("CODE", null)))).Code);
        // „state” e legat de utilizatorul care a pornit autorizarea.
        Assert.Equal(IntegrationsErrors.OAuthStateInvalid, (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new CompleteAnafAuthorization("CODE", state), Database.OtherUserId))).Code);
        Assert.Empty(Anaf.Requests);

        // ANAF refuza codul: 55003 cu motivul ANAF, conexiunea ramane neautorizata.
        Anaf.RespondJson("""{"error":"invalid_grant","error_description":"Codul a expirat"}""", System.Net.HttpStatusCode.BadRequest);
        var refused = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new CompleteAnafAuthorization("CODE", state)));
        Assert.Equal(IntegrationsErrors.OAuthRefused, refused.Code);
        Assert.Contains("Codul a expirat", refused.Message, StringComparison.Ordinal);
        Assert.Equal(AnafConnectionStatus.Unauthorized, (await Send(new ListAnafConnections())).Single(c => c.Id == connection.Id).Status);
    }

    [Fact]
    [Trait("Criteriu", "02.14-I1-A2")]
    public async Task The_daily_job_refreshes_the_access_token_and_warns_before_the_refresh_token_expires()
    {
        var connection = await Authorized("Reimprospatare", "ACCESS-OLD", "REFRESH-OLD");
        await Send(new SaveAnafCompany(connection.Id, true, true, false, null));
        // Acces sub 14 zile, refresh sub 30 de zile: reimprospatare, apoi „Expira curand” si notificarea administratorului.
        await Execute("""
            UPDATE intg.AnafConnection SET AccessTokenExpiresAt = DATEADD(DAY, 10, SYSUTCDATETIME()), RefreshTokenExpiresAt = DATEADD(DAY, 20, SYSUTCDATETIME())
            WHERE Id = @Id
            """, new { connection.Id });
        // ANAF nu trimite un refresh nou: ramane cel vechi, cu expirarea lui.
        Anaf.RespondJson("""{"access_token":"ACCESS-NEW","expires_in":7776000}""");

        await RunJob();

        var refresh = Assert.Single(Anaf.Requests, r => r.Body?.Contains("grant_type=refresh_token", StringComparison.Ordinal) == true);
        Assert.Contains("refresh_token=REFRESH-OLD", refresh.Body, StringComparison.Ordinal);
        var after = (await Send(new ListAnafConnections())).Single(c => c.Id == connection.Id);
        Assert.Equal(AnafConnectionStatus.ExpiringSoon, after.Status);
        Assert.InRange(after.AccessTokenExpiresAt!.Value, DateTime.UtcNow.AddDays(89), DateTime.UtcNow.AddDays(91));
        Assert.InRange(after.RefreshTokenExpiresAt!.Value, DateTime.UtcNow.AddDays(19), DateTime.UtcNow.AddDays(21));
        Assert.Equal("ACCESS-NEW", await AccessToken(connection.Id));
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM core.Notification WHERE UserId = @UserId AND TypeCode = N'Intg.ConnectionExpiring' AND EntityId = @Id
            """, new { UserId = Database.AdminId, connection.Id }));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%ConexiuneAnafExpira%' AND Payload LIKE N'%onnectionId\":' + CAST(@Id AS nvarchar(10)) + N'[,}]%'", new { connection.Id }));

        // A doua rulare in aceeasi zi: token-ul de acces e proaspat (nicio cerere noua), notificarea nu se dubleaza.
        var calls = Anaf.Requests.Count;
        await RunJob();
        Assert.Equal(calls, Anaf.Requests.Count);
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM core.Notification WHERE UserId = @UserId AND TypeCode = N'Intg.ConnectionExpiring' AND EntityId = @Id
            """, new { UserId = Database.AdminId, connection.Id }));

        // Refresh-ul expirat: conexiunea „Expirata”, fara apel la ANAF.
        await Execute("UPDATE intg.AnafConnection SET RefreshTokenExpiresAt = DATEADD(DAY, -1, SYSUTCDATETIME()) WHERE Id = @Id", new { connection.Id });
        await RunJob();
        Assert.Equal(calls, Anaf.Requests.Count);
        Assert.Equal(AnafConnectionStatus.Expired, (await Send(new ListAnafConnections())).Single(c => c.Id == connection.Id).Status);
    }

    [Fact]
    public async Task Changing_the_client_resets_the_authorization_and_names_are_unique()
    {
        var connection = await Authorized("Modificare", "ACCESS-M", "REFRESH-M");
        var renamed = await Send(new SaveAnafConnection(connection.Id, connection.Name + " B", connection.Environment, connection.ClientId, null, Callback,
            connection.RowVersion));
        Assert.Equal(AnafConnectionStatus.Active, renamed.Status);

        var reset = await Send(new SaveAnafConnection(connection.Id, renamed.Name, AnafEnvironment.Production, renamed.ClientId, null, Callback, renamed.RowVersion));
        Assert.Equal((AnafConnectionStatus.Unauthorized, false, (DateTime?)null), (reset.Status, reset.IsAuthorized, reset.AccessTokenExpiresAt));

        Assert.Equal("INTG_CONCURRENCY", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new SaveAnafConnection(connection.Id, renamed.Name, AnafEnvironment.Test, renamed.ClientId, null, Callback, renamed.RowVersion)))).Code);
        Assert.Equal("INTG_CONNECTION_NAME_DUPLICATE", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new SaveAnafConnection(null, renamed.Name, AnafEnvironment.Test, "alt-client", "S", Callback, null)))).Code);

        // Dezactivata: nu se poate autoriza (55004); reactivata fara token-uri: „Neautorizata”.
        var disabled = await Send(new SetAnafConnectionEnabled(connection.Id, false));
        Assert.Equal(AnafConnectionStatus.Disabled, disabled.Status);
        Assert.Equal(IntegrationsErrors.ConnectionExpired, (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new StartAnafAuthorization(connection.Id)))).Code);
        Assert.Equal(AnafConnectionStatus.Unauthorized, (await Send(new SetAnafConnectionEnabled(connection.Id, true))).Status);
        Assert.Equal("INTG_INVALID", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SetAnafConnectionEnabled(connection.Id, true)))).Code);
        Assert.Equal("INTG_CONNECTION_NOT_FOUND", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SetAnafConnectionEnabled(-1, false)))).Code);
    }

    [Fact]
    public async Task A_company_uses_one_connection_with_its_fiscal_code_and_settings_are_versioned()
    {
        var connection = await Send(new SaveAnafConnection(null, "Firme " + Guid.NewGuid().ToString("N")[..6], AnafEnvironment.Test, "client-f", "S", Callback,
            null));
        var company = await Send(new SaveAnafCompany(connection.Id, true, false, true, null), companyId: Database.OtherCompanyId);
        Assert.Equal((connection.Id, "14399840", true, false, true), (company.ConnectionId, company.FiscalCode, company.EInvoiceSendEnabled,
            company.EInvoiceInboxEnabled, company.ETransportEnabled));
        Assert.Equal("14399840", await Query<string>("SELECT Cif FROM intg.AnafCompany WHERE CompanyId = @Id", new { Id = Database.OtherCompanyId }));

        Assert.Equal("INTG_CONCURRENCY", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new SaveAnafCompany(connection.Id, false, false, false, null), companyId: Database.OtherCompanyId))).Code);
        Assert.Equal("INTG_CONNECTION_NOT_FOUND", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new SaveAnafCompany(-1, false, false, false, company.RowVersion), companyId: Database.OtherCompanyId))).Code);
        var removed = await Send(new SaveAnafCompany(null, false, false, false, company.RowVersion), companyId: Database.OtherCompanyId);
        Assert.Null(removed.ConnectionId);
        Assert.Equal("INTG_COMPANY_NOT_FOUND", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new SaveAnafCompany(connection.Id, false, false, false, null), companyId: -1))).Code);

        var settings = await Send(new GetIntegrationSettings());
        Assert.Equal((500, 14, 30, 24), (settings.CallsPerMinute, settings.AccessRefreshDays, settings.ReauthorizeAlertDays, settings.MaxAttempts));
        var saved = await Send(new SaveIntegrationSettings(400, 14, 30, 24, @"C:\Java\bin\java.exe", @"C:\DUKIntegrator", 120, settings.RowVersion));
        Assert.Equal((400, @"C:\DUKIntegrator"), (saved.CallsPerMinute, saved.DukIntegratorFolder));
        Assert.Equal("INTG_CONCURRENCY", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new SaveIntegrationSettings(500, 14, 30, 24, null, null, 120, settings.RowVersion)))).Code);
        await Assert.ThrowsAsync<ErpValidationException>(() => Send(new SaveIntegrationSettings(1500, 14, 30, 24, null, null, 120, saved.RowVersion)));
        await Send(new SaveIntegrationSettings(500, 14, 30, 24, null, null, 120, saved.RowVersion));
    }

    [Fact]
    public async Task Managing_connections_requires_the_manage_permission()
    {
        Permissions.Remove(IntegrationsPermissions.ConnectionManage);
        await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new SaveAnafConnection(null, "Fara drept", AnafEnvironment.Test, "c", "s", Callback, null)));
        Assert.NotNull(await Send(new ListAnafConnections()));
    }

    private async Task<AnafConnectionDto> Authorized(string name, string access, string refresh)
    {
        var connection = await Send(new SaveAnafConnection(null, name + " " + Guid.NewGuid().ToString("N")[..6], AnafEnvironment.Test, "client-" + name, "SECRET",
            Callback, null));
        var state = QueryOf(new Uri((await Send(new StartAnafAuthorization(connection.Id))).AuthorizeUrl))["state"];
        Anaf.RespondJson($$"""{"access_token":"{{access}}","refresh_token":"{{refresh}}","expires_in":7776000}""");
        var authorized = await Send(new CompleteAnafAuthorization("CODE", state));
        Anaf.Requests.Clear();
        return authorized;
    }

    private async Task RunJob()
    {
        await using var provider = WorkerServices();
        var job = new AnafTokenRefreshJob(provider.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System, NullLogger<AnafTokenRefreshJob>.Instance);
        await job.RunAsync(Ct);
    }

    private async Task<string?> AccessToken(int id)
    {
        await using var provider = Services(null, null);
        using var scope = provider.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<IAnafConnectionStore>().GetCredentialsAsync(id, Ct))!.AccessToken;
    }

    private static Dictionary<string, string?> QueryOf(Uri uri) =>
        uri.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2))
            .ToDictionary(p => p[0], p => (string?)Uri.UnescapeDataString(p[1]), StringComparer.Ordinal);

    private sealed record StoredSecrets(byte[] ClientSecretProtected, byte[] AccessTokenProtected, byte[] RefreshTokenProtected);
}
