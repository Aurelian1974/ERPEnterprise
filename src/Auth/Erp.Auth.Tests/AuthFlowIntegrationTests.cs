using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using Erp.Auth.Data;
using Erp.Auth.Web;
using Erp.Core.Api;
using Erp.Core.Application;
using Erp.Core.Infrastructure;
using Erp.Core.Infrastructure.Licensing;
using Erp.Security.Passwords;
using Erp.Setup.Sql;
using Erp.Setup.Sql.Administrator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;

namespace Erp.Auth.Tests;

public sealed class SqlServerFixture : SqlServerTestServer, IAsyncLifetime
{
    public ValueTask InitializeAsync() => new(StartAsync());

    public ValueTask DisposeAsync() => StopAsync();
}

[CollectionDefinition(Name)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerFixture>
{
    public const string Name = "AuthSqlServer";
}

/// <summary>
/// Baza ERP_IT_AUTH: administratorul creat ca la instalare (parola temporara, 2FA obligatoriu) si conturi obisnuite
/// create direct, cu hash compatibil ASP.NET Core Identity.
/// </summary>
public sealed class AuthDatabase(SqlServerFixture sql) : IAsyncLifetime
{
    public const string UserPassword = "Contabil#2026x";

    public string ConnectionString { get; private set; } = string.Empty;

    public string AdminTemporaryPassword { get; private set; } = string.Empty;

    public async ValueTask InitializeAsync()
    {
        ConnectionString = await sql.CreateErpDatabaseAsync("ERP_IT_AUTH", CancellationToken.None);
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        var admin = await new InitialAdminCreator(sql.Operator())
            .CreateAsync(connection, new InitialAdminRequest("administrator", "Administrator ERP", null, "test", "IT"), CancellationToken.None);
        AdminTemporaryPassword = admin.TemporaryPassword!;
        foreach (var user in new[] { "operator.it", "blocat.it", "revocat.it", "inactiv.it", "parola2fa.it", "parolacurenta.it", "coduri.it", "cod2fa.it", "uitat.it", "limita.it", "concediat.it", "faraemail.it", "unicafolosire.it", "dezactivare.it", "simultan.it", "blocarecoduri.it", "pagina2fa.it", "rezervagresit.it", "faranucleu.it", "concurent2fa.it", "concurentactivare.it", "blocatintretimp.it", "blocatintretimp2fa.it", "blocatpasul2.it", "cheie2fa.it", "schimbat2fa.it" })
        {
            await CreateUserAsync(connection, user);
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public async Task<T> ScalarAsync<T>(string query, object? parameters = null)
    {
        await using var connection = new SqlConnection(ConnectionString);
        return (await connection.ExecuteScalarAsync<T>(query, parameters))!;
    }

    public async Task ExecuteAsync(string statement, object? parameters = null)
    {
        await using var connection = new SqlConnection(ConnectionString);
        await connection.ExecuteAsync(statement, parameters);
    }

    private static Task CreateUserAsync(SqlConnection connection, string userName) => connection.ExecuteAsync("""
        DECLARE @SubjectId uniqueidentifier = NEWID();
        INSERT INTO core.[User] (SubjectId, UserName, DisplayName, IsActive, IsSystem, CreatedBy)
        VALUES (@SubjectId, @UserName, @UserName, 1, 1, 1);
        INSERT INTO core.UserRoleAssignment (UserId, RoleId, CompanyId, CreatedBy)
        SELECT SCOPE_IDENTITY(), Id, NULL, 1 FROM core.Role WHERE Code = N'STANDARD';
        INSERT INTO ids.UserAccount (SubjectId, UserName, NormalizedUserName, PasswordHash, PasswordChangedAt, SecurityStamp, ConcurrencyStamp, CreatedBy)
        VALUES (@SubjectId, @UserName, UPPER(@UserName), @PasswordHash, SYSUTCDATETIME(), @SecurityStamp, @ConcurrencyStamp, 1);
        """, new
    {
        UserName = userName,
        PasswordHash = IdentityPasswordHasher.Hash(UserPassword),
        SecurityStamp = AccountStamps.NewSecurityStamp(),
        ConcurrencyStamp = AccountStamps.NewConcurrencyStamp(),
    });
}

/// <summary>
/// Autentificarea cap-coada pe SQL Server real, prin aceleasi middleware-uri ca Erp.Host (08 8.7, 8.8; 02.01 11.2):
/// parola temporara schimbata obligatoriu, 2FA cu cod TOTP si coduri de rezerva, blocarea dupa 5 incercari (A20),
/// antiforgery pe API si revocarea sesiunilor.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class AuthFlowIntegrationTests(AuthDatabase database) : IClassFixture<AuthDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Criteriu", "08-IA-06")]
    public async Task Administrator_logs_in_with_any_case_changes_the_temporary_password_then_enables_2fa()
    {
        await using var host = await TestHost.StartAsync(database.ConnectionString);
        var browser = host.Browser();

        var login = await browser.PostFormAsync("/account/login", "/account/login",
            new() { ["UserName"] = "ADMINISTRATOR", ["Password"] = database.AdminTemporaryPassword });
        Assert.Equal("/account/password", login.Headers.Location?.OriginalString);
        Assert.Contains(login.Headers.GetValues("Set-Cookie"), c => c.StartsWith(AuthRegistration.ApplicationCookie + "=", StringComparison.Ordinal)
            && c.Contains("secure", StringComparison.OrdinalIgnoreCase) && c.Contains("httponly", StringComparison.OrdinalIgnoreCase)
            && c.Contains("samesite=strict", StringComparison.OrdinalIgnoreCase));

        Assert.Equal("IDS_PASSWORD_CHANGE_REQUIRED", await browser.ProblemCodeAsync("/api/core/me", HttpStatusCode.Forbidden));
        Assert.Equal("/account/password", (await browser.GetAsync("/account/2fa")).Headers.Location?.OriginalString);

        var reused = await browser.PostFormAsync("/account/password", "/account/password",
            new() { ["NewPassword"] = database.AdminTemporaryPassword, ["ConfirmPassword"] = database.AdminTemporaryPassword });
        Assert.Equal(HttpStatusCode.OK, reused.StatusCode);
        Assert.Contains("diferită de ultimele 5", await reused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        var weak = await browser.PostFormAsync("/account/password", "/account/password",
            new() { ["NewPassword"] = "administrator1A", ["ConfirmPassword"] = "administrator1A" });
        Assert.Contains("numele de utilizator", await weak.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        const string newPassword = "Noua#Parola2026";
        var changed = await browser.PostFormAsync("/account/password", "/account/password",
            new() { ["NewPassword"] = newPassword, ["ConfirmPassword"] = newPassword });
        Assert.Equal("/account/login?Message=changed", changed.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/core/me")).StatusCode);
        Assert.Equal(0, await database.ScalarAsync<int>("SELECT COUNT(*) FROM ids.UserSession s JOIN ids.UserAccount a ON a.Id = s.UserAccountId WHERE a.UserName = N'administrator' AND s.RevokedAt IS NULL;"));
        Assert.Equal(0, await database.ScalarAsync<int>("SELECT CAST(MustChangePassword AS int) FROM ids.UserAccount WHERE UserName = N'administrator';"));

        var again = await browser.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = "administrator", ["Password"] = newPassword });
        Assert.Equal("/account/2fa", again.Headers.Location?.OriginalString);
        Assert.Equal("IDS_TWO_FACTOR_SETUP_REQUIRED", await browser.ProblemCodeAsync("/api/core/me", HttpStatusCode.Forbidden));

        var setup = await (await browser.GetAsync("/account/2fa")).Content.ReadAsStringAsync(Ct);
        var key = Regex.Match(setup, "class=\"key\">([A-Z2-7 ]+)<").Groups[1].Value.Replace(" ", string.Empty, StringComparison.Ordinal);
        Assert.NotEmpty(key);
        var wrong = await browser.PostFormAsync("/account/2fa", "/account/2fa", new() { ["Code"] = "000000", ["Password"] = newPassword });
        Assert.Contains("nu este corect", await wrong.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        var enabled = await browser.PostFormAsync("/account/2fa", "/account/2fa", new() { ["Code"] = Totp.Compute(key, DateTimeOffset.UtcNow), ["Password"] = newPassword });
        var recoveryCodes = Regex.Matches(await enabled.Content.ReadAsStringAsync(Ct), "<span>([A-Z0-9-]{8,})</span>").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(10, recoveryCodes.Count);

        var me = await browser.GetAsync("/api/core/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Contains("Core.User.Manage", await me.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        // A doua autentificare cere al doilea pas; un cod de rezerva merge o singura data.
        var logout = await browser.PostFormAsync("/account/logout", "/account/password", []);
        Assert.Equal("/account/login?Message=signedout", logout.Headers.Location?.OriginalString);
        var withTwoFactor = await browser.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = "Administrator", ["Password"] = newPassword });
        Assert.StartsWith("/account/login-2fa", withTwoFactor.Headers.Location?.OriginalString, StringComparison.Ordinal);
        // Un cod care nu are 6 cifre nu consumă o încercare.
        var malformed = await browser.PostFormAsync("/account/login-2fa", "/account/login-2fa", new() { ["Code"] = "12-34" });
        Assert.Contains("are 6 cifre", await malformed.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(0, await database.ScalarAsync<int>("SELECT AccessFailedCount FROM ids.UserAccount WHERE UserName = N'administrator';"));
        var recovered = await browser.PostFormAsync("/account/login-2fa?UseRecoveryCode=true", "/account/login-2fa?UseRecoveryCode=true",
            new() { ["Code"] = recoveryCodes[0].ToLowerInvariant(), ["UseRecoveryCode"] = "true" });
        Assert.Equal("/", recovered.Headers.Location?.OriginalString);

        // Autentificat, /account/login trimite în aplicație; formularul de ieșire e pe /account/password.
        Assert.Equal("/", (await browser.GetAsync("/account/login")).Headers.Location?.OriginalString);
        await browser.PostFormAsync("/account/logout", "/account/password", []);
        await browser.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = "administrator", ["Password"] = newPassword });
        var reusedCode = await browser.PostFormAsync("/account/login-2fa?UseRecoveryCode=true", "/account/login-2fa?UseRecoveryCode=true",
            new() { ["Code"] = recoveryCodes[0], ["UseRecoveryCode"] = "true" });
        Assert.Equal(HttpStatusCode.OK, reusedCode.StatusCode);
        Assert.Contains("nu este corect", await reusedCode.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(9, await database.ScalarAsync<int>("SELECT COUNT(*) FROM ids.UserRecoveryCode r JOIN ids.UserAccount a ON a.Id = r.UserAccountId WHERE a.UserName = N'administrator' AND r.UsedAt IS NULL;"));
        Assert.Equal(1, await database.ScalarAsync<int>(
            "SELECT COUNT(*) FROM ids.UserAccount WHERE UserName = N'administrator' AND TwoFactorEnabled = 1 AND AuthenticatorKeyEncrypted IS NOT NULL;"));
        Assert.Equal(0, await database.ScalarAsync<int>(
            "SELECT COUNT(*) FROM core.LoginEvent WHERE UserName = N'administrator' AND Success = 1 AND UserId IS NULL;"));
    }

    [Fact]
    [Trait("Criteriu", "02.01-A20")]
    public async Task Five_wrong_passwords_lock_the_account_log_every_attempt_and_queue_one_admin_notification()
    {
        await using var host = await TestHost.StartAsync(database.ConnectionString);
        var browser = host.Browser();

        for (var attempt = 1; attempt <= 5; attempt++)
        {
            var response = await browser.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = "blocat.it", ["Password"] = "Gresita#" + attempt + "xyz" });
            var html = await response.Content.ReadAsStringAsync(Ct);
            Assert.Contains(attempt < 5 ? "nu sunt corecte" : "blocat temporar", html, StringComparison.Ordinal);
        }

        var correctButLocked = await browser.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = "blocat.it", ["Password"] = AuthDatabase.UserPassword });
        Assert.Contains("blocat temporar", await correctButLocked.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        Assert.Equal(4, await database.ScalarAsync<int>("SELECT COUNT(*) FROM core.LoginEvent WHERE UserName = N'blocat.it' AND FailureReason = 'InvalidCredentials';"));
        Assert.Equal(2, await database.ScalarAsync<int>("SELECT COUNT(*) FROM core.LoginEvent WHERE UserName = N'blocat.it' AND FailureReason = 'LockedOut' AND UserId IS NOT NULL;"));
        Assert.Equal(1, await database.ScalarAsync<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType = N'Erp.Core.Contracts.UtilizatorBlocat' AND JSON_VALUE(Payload, '$.userName') = N'blocat.it';"));
        Assert.Equal(1, await database.ScalarAsync<int>("SELECT COUNT(*) FROM ids.UserAccount WHERE UserName = N'blocat.it' AND LockoutEndAt > SYSUTCDATETIME();"));
    }

    [Fact]
    public async Task Unknown_user_and_wrong_password_get_the_same_message_and_are_both_logged()
    {
        await using var host = await TestHost.StartAsync(database.ConnectionString);
        var browser = host.Browser();

        var unknown = await (await browser.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = "nimeni.it", ["Password"] = "Oarecare#2026x" })).Content.ReadAsStringAsync(Ct);
        var wrong = await (await browser.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = "operator.it", ["Password"] = "Oarecare#2026x" })).Content.ReadAsStringAsync(Ct);

        Assert.Contains("Utilizatorul sau parola nu sunt corecte.", unknown, StringComparison.Ordinal);
        Assert.Contains("Utilizatorul sau parola nu sunt corecte.", wrong, StringComparison.Ordinal);
        Assert.Equal(1, await database.ScalarAsync<int>("SELECT COUNT(*) FROM core.LoginEvent WHERE UserName = N'nimeni.it' AND UserId IS NULL AND Success = 0;"));
        Assert.Equal(1, await database.ScalarAsync<int>("SELECT AccessFailedCount FROM ids.UserAccount WHERE UserName = N'operator.it';"));
    }

    [Fact]
    public async Task Api_writes_with_the_cookie_require_the_antiforgery_header()
    {
        await using var host = await TestHost.StartAsync(database.ConnectionString);
        var browser = host.Browser();
        var login = await browser.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = "operator.it", ["Password"] = AuthDatabase.UserPassword });
        Assert.Equal("/", login.Headers.Location?.OriginalString);

        Assert.Equal(ApiAntiforgeryMiddleware.InvalidCode, await browser.ProblemCodeAsync("/api/test/echo", HttpStatusCode.Forbidden, HttpMethod.Post));

        Assert.Equal(HttpStatusCode.NoContent, (await browser.GetAsync("/api/antiforgery")).StatusCode);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/test/echo");
        request.Headers.Add(AuthRegistration.AntiforgeryHeader, browser.Cookie(AuthRegistration.AntiforgeryRequestCookie));
        Assert.Equal(HttpStatusCode.NoContent, (await browser.SendAsync(request)).StatusCode);
    }

    [Fact]
    [Trait("Criteriu", "02.01-11.2")]
    public async Task Wrong_passwords_on_the_2fa_screen_lock_the_account_and_close_the_session()
    {
        await using var host = await TestHost.StartAsync(database.ConnectionString, validateEveryRequest: true);
        var browser = host.Browser();
        await browser.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = "parola2fa.it", ["Password"] = AuthDatabase.UserPassword });
        Assert.Equal(HttpStatusCode.NoContent, (await browser.GetAsync("/api/antiforgery")).StatusCode);

        async Task<(HttpStatusCode Status, string? Code)> EnableAsync(string password)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/account/two-factor/enable")
            {
                Content = JsonContent.Create(new { password, code = "123456" }),
            };
            request.Headers.Add(AuthRegistration.AntiforgeryHeader, browser.Cookie(AuthRegistration.AntiforgeryRequestCookie));
            using var response = await browser.SendAsync(request);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
            return (response.StatusCode, body.RootElement.GetProperty("code").GetString());
        }

        for (var attempt = 1; attempt < 5; attempt++)
        {
            Assert.Equal((HttpStatusCode.BadRequest, "IDS_PASSWORD_WRONG"), await EnableAsync("Gresita#" + attempt + "xyz"));
        }

        Assert.Equal((HttpStatusCode.Unauthorized, "IDS_ACCOUNT_LOCKED"), await EnableAsync("Gresita#5xyz"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/core/me")).StatusCode);
        Assert.Equal(1, await database.ScalarAsync<int>("SELECT COUNT(*) FROM ids.UserAccount WHERE UserName = N'parola2fa.it' AND LockoutEndAt > SYSUTCDATETIME();"));
        Assert.Equal(1, await database.ScalarAsync<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType = N'Erp.Core.Contracts.UtilizatorBlocat' AND JSON_VALUE(Payload, '$.userName') = N'parola2fa.it';"));
    }

    [Fact]
    [Trait("Criteriu", "02.01-11.2")]
    public async Task Wrong_app_codes_on_the_2fa_screen_lock_the_account_and_close_the_session()
    {
        await using var host = await TestHost.StartAsync(database.ConnectionString, validateEveryRequest: true);
        var browser = host.Browser();
        await browser.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = "cod2fa.it", ["Password"] = AuthDatabase.UserPassword });
        Assert.Equal(HttpStatusCode.NoContent, (await browser.GetAsync("/api/antiforgery")).StatusCode);
        using var status = JsonDocument.Parse(await (await browser.GetAsync("/api/account/two-factor")).Content.ReadAsStringAsync(Ct));
        var key = status.RootElement.GetProperty("sharedKey").GetString()!.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        // Coduri de 6 cifre care nu sunt ale cheii: diferite de codurile ferestrelor din jurul momentului de acum.
        var near = Enumerable.Range(-10, 21).Select(step => Totp.Compute(key, DateTimeOffset.UtcNow.AddSeconds(30 * step))).ToHashSet(StringComparer.Ordinal);
        var notMine = Enumerable.Range(0, 100).Select(n => n.ToString("D6", System.Globalization.CultureInfo.InvariantCulture)).Where(c => !near.Contains(c)).Take(5).ToList();
        const string failed = "SELECT AccessFailedCount FROM ids.UserAccount WHERE UserName = N'cod2fa.it';";

        async Task<(HttpStatusCode Status, string? Code)> EnableAsync(string code)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/account/two-factor/enable")
            {
                Content = JsonContent.Create(new { password = AuthDatabase.UserPassword, code }),
            };
            request.Headers.Add(AuthRegistration.AntiforgeryHeader, browser.Cookie(AuthRegistration.AntiforgeryRequestCookie));
            using var response = await browser.SendAsync(request);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
            return (response.StatusCode, body.RootElement.GetProperty("code").GetString());
        }

        // Un cod care nu are 6 cifre nu consuma o incercare.
        Assert.Equal((HttpStatusCode.BadRequest, TwoFactorApi.InvalidCode), await EnableAsync("12-34"));
        Assert.Equal(0, await database.ScalarAsync<int>(failed));

        for (var attempt = 0; attempt < 4; attempt++)
        {
            Assert.Equal((HttpStatusCode.BadRequest, TwoFactorApi.InvalidCode), await EnableAsync(notMine[attempt]));
            Assert.Equal(attempt + 1, await database.ScalarAsync<int>(failed));
        }

        Assert.Equal((HttpStatusCode.Unauthorized, TwoFactorApi.LockedOut), await EnableAsync(notMine[4]));
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/core/me")).StatusCode);
        Assert.Equal(0, await database.ScalarAsync<int>("SELECT CAST(TwoFactorEnabled AS int) FROM ids.UserAccount WHERE UserName = N'cod2fa.it';"));
        Assert.Equal(1, await database.ScalarAsync<int>("SELECT COUNT(*) FROM ids.UserAccount WHERE UserName = N'cod2fa.it' AND LockoutEndAt > SYSUTCDATETIME();"));
        Assert.Equal(1, await database.ScalarAsync<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType = N'Erp.Core.Contracts.UtilizatorBlocat' AND JSON_VALUE(Payload, '$.userName') = N'cod2fa.it';"));
    }

    [Fact]
    [Trait("Criteriu", "02.01-11.2")]
    public async Task Recovery_codes_are_replaced_with_the_password_and_an_app_code_without_disabling_2fa()
    {
        await using var host = await TestHost.StartAsync(database.ConnectionString);
        var browser = host.Browser();
        await browser.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = "coduri.it", ["Password"] = AuthDatabase.UserPassword });
        Assert.Equal(HttpStatusCode.NoContent, (await browser.GetAsync("/api/antiforgery")).StatusCode);

        async Task<(HttpStatusCode Status, JsonElement Body)> PostAsync(string path, string password, string code)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(new { password, code }) };
            request.Headers.Add(AuthRegistration.AntiforgeryHeader, browser.Cookie(AuthRegistration.AntiforgeryRequestCookie));
            using var response = await browser.SendAsync(request);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
            return (response.StatusCode, body.RootElement.Clone());
        }

        static List<string> Codes(JsonElement body) => [.. body.GetProperty("codes").EnumerateArray().Select(c => c.GetString()!)];
        const string regenerate = "/api/account/two-factor/recovery-codes";
        const string unused = "SELECT COUNT(*) FROM ids.UserRecoveryCode r JOIN ids.UserAccount a ON a.Id = r.UserAccountId WHERE a.UserName = N'coduri.it' AND r.UsedAt IS NULL;";

        // Fara 2FA activ nu exista coduri de inlocuit.
        using var status = JsonDocument.Parse(await (await browser.GetAsync("/api/account/two-factor")).Content.ReadAsStringAsync(Ct));
        var key = status.RootElement.GetProperty("sharedKey").GetString()!.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        var refused = await PostAsync(regenerate, AuthDatabase.UserPassword, Totp.Compute(key, DateTimeOffset.UtcNow));
        Assert.Equal((HttpStatusCode.Conflict, TwoFactorApi.NotEnabled), (refused.Status, refused.Body.GetProperty("code").GetString()));

        var enabled = await PostAsync("/api/account/two-factor/enable", AuthDatabase.UserPassword, Totp.Compute(key, DateTimeOffset.UtcNow));
        Assert.Equal(HttpStatusCode.OK, enabled.Status);
        var oldCodes = Codes(enabled.Body);
        Assert.Equal(10, oldCodes.Count);

        // Parola gresita si codul gresit sunt refuzate pe campul lor, iar codurile vechi raman.
        var wrongPassword = await PostAsync(regenerate, "Gresita#1xyz", Totp.Compute(key, DateTimeOffset.UtcNow));
        Assert.Equal((HttpStatusCode.BadRequest, TwoFactorApi.WrongPassword), (wrongPassword.Status, wrongPassword.Body.GetProperty("code").GetString()));
        var malformedCode = await PostAsync(regenerate, AuthDatabase.UserPassword, "12-34");
        Assert.Equal((HttpStatusCode.BadRequest, TwoFactorApi.InvalidCode), (malformedCode.Status, malformedCode.Body.GetProperty("code").GetString()));
        // Un cod de 6 cifre care nu e al cheii: diferit de codurile ferestrelor din jurul momentului de acum.
        var near = Enumerable.Range(-10, 21).Select(step => Totp.Compute(key, DateTimeOffset.UtcNow.AddSeconds(30 * step))).ToHashSet(StringComparer.Ordinal);
        var notMine = Enumerable.Range(0, 100).Select(n => n.ToString("D6", System.Globalization.CultureInfo.InvariantCulture)).First(c => !near.Contains(c));
        var wrongCode = await PostAsync(regenerate, AuthDatabase.UserPassword, notMine);
        Assert.Equal((HttpStatusCode.BadRequest, TwoFactorApi.InvalidCode), (wrongCode.Status, wrongCode.Body.GetProperty("code").GetString()));
        Assert.Equal(10, await database.ScalarAsync<int>(unused));

        // Codul urmator: cel de acum s-a folosit deja la activare (R95).
        var replaced = await PostAsync(regenerate, AuthDatabase.UserPassword, Totp.Compute(key, DateTimeOffset.UtcNow.AddSeconds(30)));
        Assert.Equal(HttpStatusCode.OK, replaced.Status);
        var newCodes = Codes(replaced.Body);
        Assert.Equal(10, newCodes.Count);
        Assert.Empty(newCodes.Intersect(oldCodes));
        // Codul corect readuce la zero incercarile esuate (o parola si un cod gresite mai sus).
        Assert.Equal(0, await database.ScalarAsync<int>("SELECT AccessFailedCount FROM ids.UserAccount WHERE UserName = N'coduri.it';"));
        Assert.Equal(10, await database.ScalarAsync<int>(unused));
        Assert.Equal(1, await database.ScalarAsync<int>("SELECT CAST(TwoFactorEnabled AS int) FROM ids.UserAccount WHERE UserName = N'coduri.it';"));
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/core/me")).StatusCode);

        // La urmatoarea autentificare un cod vechi nu mai merge, unul nou da.
        await browser.PostFormAsync("/account/logout", "/account/password", []);
        var login = await browser.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = "coduri.it", ["Password"] = AuthDatabase.UserPassword });
        Assert.StartsWith("/account/login-2fa", login.Headers.Location?.OriginalString, StringComparison.Ordinal);
        var withOld = await browser.PostFormAsync("/account/login-2fa?UseRecoveryCode=true", "/account/login-2fa?UseRecoveryCode=true",
            new() { ["Code"] = oldCodes[0], ["UseRecoveryCode"] = "true" });
        Assert.Equal(HttpStatusCode.OK, withOld.StatusCode);
        Assert.Contains("nu este corect", await withOld.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        var withNew = await browser.PostFormAsync("/account/login-2fa?UseRecoveryCode=true", "/account/login-2fa?UseRecoveryCode=true",
            new() { ["Code"] = newCodes[0], ["UseRecoveryCode"] = "true" });
        Assert.Equal("/", withNew.Headers.Location?.OriginalString);
    }

    /// <summary>Autentificare cu parola si antetul antiforgery luat; intoarce trimiterile catre /api/account/two-factor.</summary>
    private static async Task<(Browser Browser, Func<string, object, Task<(HttpStatusCode Status, string? Code)>> Post, string Key)> OpenTwoFactorAsync(
        TestHost host, string userName)
    {
        var browser = host.Browser();
        await browser.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = userName, ["Password"] = AuthDatabase.UserPassword });
        Assert.Equal(HttpStatusCode.NoContent, (await browser.GetAsync("/api/antiforgery")).StatusCode);

        async Task<(HttpStatusCode Status, string? Code)> PostAsync(string action, object body)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/account/two-factor/" + action) { Content = JsonContent.Create(body) };
            request.Headers.Add(AuthRegistration.AntiforgeryHeader, browser.Cookie(AuthRegistration.AntiforgeryRequestCookie));
            using var response = await browser.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync(Ct);
            if (text.Length == 0)
            {
                return (response.StatusCode, null);
            }

            using var parsed = JsonDocument.Parse(text);
            return (response.StatusCode, parsed.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null);
        }

        return (browser, PostAsync, await SharedKeyAsync(browser));
    }

    private static async Task<string> SharedKeyAsync(Browser browser)
    {
        using var status = JsonDocument.Parse(await (await browser.GetAsync("/api/account/two-factor")).Content.ReadAsStringAsync(Ct));
        return status.RootElement.GetProperty("sharedKey").GetString()!.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
    }

    /// <summary>Coduri de 6 cifre care nu sunt ale cheii, in niciuna dintre ferestrele din jurul momentului de acum.</summary>
    private static List<string> WrongCodes(string key, int count)
    {
        var near = Enumerable.Range(-10, 21).Select(step => Totp.Compute(key, DateTimeOffset.UtcNow.AddSeconds(30 * step))).ToHashSet(StringComparer.Ordinal);
        return [.. Enumerable.Range(0, 100).Select(n => n.ToString("D6", System.Globalization.CultureInfo.InvariantCulture)).Where(c => !near.Contains(c)).Take(count)];
    }

    [Fact]
    [Trait("Criteriu", "02.01-11.2")]
    public async Task An_app_code_works_once_in_the_session_and_at_sign_in()
    {
        await using var host = await TestHost.StartAsync(database.ConnectionString);
        var (browser, post, key) = await OpenTwoFactorAsync(host, "unicafolosire.it");
        var start = DateTimeOffset.UtcNow;
        string Code(int step) => Totp.Compute(key, start.AddSeconds(30 * step));
        const string password = AuthDatabase.UserPassword;

        Assert.Equal((HttpStatusCode.OK, null), await post("enable", new { password, code = Code(0) }));
        Assert.Equal((HttpStatusCode.BadRequest, TwoFactorApi.ReusedCode), await post("recovery-codes", new { password, code = Code(0) }));
        Assert.Equal((HttpStatusCode.OK, null), await post("recovery-codes", new { password, code = Code(1) }));
        // Si un cod mai vechi decat ultimul folosit e refuzat, chiar daca e inca in fereastra de toleranta.
        Assert.Equal((HttpStatusCode.BadRequest, TwoFactorApi.ReusedCode), await post("recovery-codes", new { password, code = Code(0) }));

        await browser.PostFormAsync("/account/logout", "/account/password", []);
        await browser.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = "unicafolosire.it", ["Password"] = password });
        var reused = await browser.PostFormAsync("/account/login-2fa", "/account/login-2fa", new() { ["Code"] = Code(1) });
        Assert.Contains("deja folosit", await reused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        var next = await browser.PostFormAsync("/account/login-2fa", "/account/login-2fa", new() { ["Code"] = Code(2) });
        Assert.Equal("/", next.Headers.Location?.OriginalString);
    }

    [Fact]
    [Trait("Criteriu", "02.01-11.2")]
    public async Task Disabling_2fa_requires_the_password_and_an_app_code()
    {
        await using var host = await TestHost.StartAsync(database.ConnectionString);
        var (browser, post, key) = await OpenTwoFactorAsync(host, "dezactivare.it");
        var start = DateTimeOffset.UtcNow;
        const string password = AuthDatabase.UserPassword;
        const string enabled = "SELECT CAST(TwoFactorEnabled AS int) FROM ids.UserAccount WHERE UserName = N'dezactivare.it';";

        Assert.Equal((HttpStatusCode.OK, null), await post("enable", new { password, code = Totp.Compute(key, start) }));
        Assert.Equal((HttpStatusCode.BadRequest, TwoFactorApi.InvalidCode), await post("disable", new { password, code = "" }));
        Assert.Equal((HttpStatusCode.BadRequest, TwoFactorApi.InvalidCode), await post("disable", new { password, code = WrongCodes(key, 1)[0] }));
        Assert.Equal((HttpStatusCode.BadRequest, TwoFactorApi.WrongPassword), await post("disable", new { password = "Gresita#1xyz", code = Totp.Compute(key, start.AddSeconds(30)) }));
        var page = await browser.PostFormAsync("/account/2fa?handler=Disable", "/account/2fa", new() { ["Password"] = password, ["Code"] = "" });
        Assert.Contains("nu este corect", await page.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(1, await database.ScalarAsync<int>(enabled));

        Assert.Equal((HttpStatusCode.NoContent, null), await post("disable", new { password, code = Totp.Compute(key, start.AddSeconds(30)) }));
        Assert.Equal(0, await database.ScalarAsync<int>(enabled));

        // Cheia noua incepe fara cod folosit: codul ei de acum merge, desi cheia veche folosise deja intervalul acesta. Apoi dezactivarea din pagina.
        var newKey = await SharedKeyAsync(browser);
        Assert.NotEqual(key, newKey);
        Assert.Equal((HttpStatusCode.OK, null), await post("enable", new { password, code = Totp.Compute(newKey, start) }));
        var disabled = await browser.PostFormAsync("/account/2fa?handler=Disable", "/account/2fa",
            new() { ["Password"] = password, ["Code"] = Totp.Compute(newKey, start.AddSeconds(30)) });
        Assert.Contains("a fost dezactivată", await disabled.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(0, await database.ScalarAsync<int>(enabled));
    }

    [Fact]
    [Trait("Criteriu", "02.01-11.2")]
    public async Task Two_factor_writes_refused_by_a_concurrent_change_are_not_reported_as_done()
    {
        await using var host = await TestHost.StartAsync(database.ConnectionString);
        var (_, post, key) = await OpenTwoFactorAsync(host, "concurent2fa.it");
        Assert.Equal((HttpStatusCode.OK, null), await post("enable", new { password = AuthDatabase.UserPassword, code = Totp.Compute(key, DateTimeOffset.UtcNow) }));
        const string state = """
            SELECT CONCAT(CAST(a.TwoFactorEnabled AS int), '|', IIF(a.AuthenticatorKeyEncrypted IS NULL, 0, 1), '|', a.AccessFailedCount, '|',
                (SELECT COUNT(*) FROM ids.UserRecoveryCode r WHERE r.UserAccountId = a.Id AND r.UsedAt IS NULL))
            FROM ids.UserAccount a WHERE a.UserName = @UserName;
            """;
        Task<string> StateAsync(string userName) => database.ScalarAsync<string>(state, new { UserName = userName });
        // Alta cerere scrie contul intre citirea lui si scrierea de aici (o incercare gresita din alta sesiune): ConcurrencyStamp se schimba.
        Task ChangeAsync(string userName, string set) =>
            database.ExecuteAsync($"UPDATE ids.UserAccount SET {set}, ConcurrencyStamp = CONVERT(nvarchar(36), NEWID()) WHERE UserName = @UserName;", new { UserName = userName });

        await using var scope = host.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<UserAccount>>();
        var flow = scope.ServiceProvider.GetRequiredService<AccountFlow>();

        // Dezactivarea refuzata nu schimba nimic: 2FA, cheia si codurile raman, iar contul se reciteste.
        var stale = (await users.FindByNameAsync("concurent2fa.it"))!;
        await ChangeAsync("concurent2fa.it", "AccessFailedCount = 2");
        Assert.False(await flow.DisableTwoFactorAsync(stale));
        Assert.Equal("1|1|2|10", await StateAsync("concurent2fa.it"));
        Assert.True(stale.TwoFactorEnabled);
        Assert.Equal(2, stale.AccessFailedCount);

        // Codurile de rezerva noi se salveaza si se intorc si cu starea contului veche (nu mai depind de scrierea contului).
        stale = (await users.FindByNameAsync("concurent2fa.it"))!;
        await ChangeAsync("concurent2fa.it", "AccessFailedCount = 3");
        Assert.Equal(10, (await users.GenerateNewTwoFactorRecoveryCodesAsync(stale, 10))!.Count());
        Assert.Equal("1|1|3|10", await StateAsync("concurent2fa.it"));

        // Codul corect readuce incercarile la zero peste scrierea concurenta; contul blocat intre timp ramane blocat.
        Assert.True((await users.ResetAccessFailedCountAsync(stale)).Succeeded);
        Assert.Equal("1|1|0|10", await StateAsync("concurent2fa.it"));
        await ChangeAsync("concurent2fa.it", "AccessFailedCount = 1");
        stale = (await users.FindByNameAsync("concurent2fa.it"))!;
        await ChangeAsync("concurent2fa.it", "AccessFailedCount = 5, LockoutEndAt = DATEADD(minute, 15, SYSUTCDATETIME())");
        Assert.False((await users.ResetAccessFailedCountAsync(stale)).Succeeded);
        Assert.Equal("1|1|5|10", await StateAsync("concurent2fa.it"));

        // In flux: codul corect, dar contul blocat intre timp de alte cereri, raspunde „blocat”, nu „corect”, deci dezactivarea nu mai urmeaza.
        await ChangeAsync("concurent2fa.it", "AccessFailedCount = 1, LockoutEndAt = NULL");
        stale = (await users.FindByNameAsync("concurent2fa.it"))!;
        await ChangeAsync("concurent2fa.it", "AccessFailedCount = 5, LockoutEndAt = DATEADD(minute, 15, SYSUTCDATETIME())");
        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        Assert.Equal(PasswordCheck.LockedOut, await flow.CheckAuthenticatorCodeAsync(stale, Totp.Compute(key, DateTimeOffset.UtcNow.AddSeconds(30))));
        Assert.Equal("1|1|5|10", await StateAsync("concurent2fa.it"));

        // Activarea refuzata: 2FA ramane oprit, fara coduri de rezerva.
        var inactive = (await users.FindByNameAsync("concurentactivare.it"))!;
        await ChangeAsync("concurentactivare.it", "AccessFailedCount = 1");
        Assert.Null(await flow.EnableTwoFactorAsync(inactive, 10));
        Assert.Equal("0|0|1|0", await StateAsync("concurentactivare.it"));
        Assert.False(inactive.TwoFactorEnabled);
    }

    [Fact]
    [Trait("Criteriu", "02.01-A20")]
    public async Task Correct_password_or_code_does_not_open_an_account_locked_after_the_request_read_it()
    {
        await using var host = await TestHost.StartAsync(database.ConnectionString);
        var (_, post, key) = await OpenTwoFactorAsync(host, "blocatintretimp2fa.it");
        Assert.Equal((HttpStatusCode.OK, null), await post("enable", new { password = AuthDatabase.UserPassword, code = Totp.Compute(key, DateTimeOffset.UtcNow) }));
        const string state = "SELECT CONCAT(AccessFailedCount, '|', IIF(LockoutEndAt > SYSUTCDATETIME(), 1, 0)) FROM ids.UserAccount WHERE UserName = @UserName;";
        Task<string> StateAsync(string userName) => database.ScalarAsync<string>(state, new { UserName = userName });
        // Cererile gresite pornite odata cu cea corecta blocheaza contul dupa ce aceasta l-a citit, cu numaratoarea la zero (R140).
        Task LockAsync(string userName) => database.ExecuteAsync("""
            UPDATE ids.UserAccount SET AccessFailedCount = 5, LockoutEndAt = DATEADD(minute, 15, SYSUTCDATETIME()), ConcurrencyStamp = CONVERT(nvarchar(36), NEWID())
            WHERE UserName = @UserName;
            """, new { UserName = userName });
        Task UnlockAsync(string userName) =>
            database.ExecuteAsync("UPDATE ids.UserAccount SET AccessFailedCount = 0, LockoutEndAt = NULL WHERE UserName = @UserName;", new { UserName = userName });

        await using var scope = host.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        var users = scope.ServiceProvider.GetRequiredService<UserManager<UserAccount>>();
        var signIn = scope.ServiceProvider.GetRequiredService<SignInManager<UserAccount>>();
        var flow = scope.ServiceProvider.GetRequiredService<AccountFlow>();

        // Readucerea la zero nu mai trece de blocare doar pentru ca numaratoarea citita era zero.
        var stale = (await users.FindByNameAsync("blocatintretimp.it"))!;
        await LockAsync("blocatintretimp.it");
        Assert.False((await users.ResetAccessFailedCountAsync(stale)).Succeeded);
        Assert.Equal("5|1", await StateAsync("blocatintretimp.it"));

        // Autentificarea cu parola corecta raspunde „blocat”, nu „reusit” si nici „parola gresita”.
        await UnlockAsync("blocatintretimp.it");
        stale = (await users.FindByNameAsync("blocatintretimp.it"))!;
        await LockAsync("blocatintretimp.it");
        Assert.True((await signIn.CheckPasswordSignInAsync(stale, AuthDatabase.UserPassword, lockoutOnFailure: true)).IsLockedOut);
        Assert.Equal("5|1", await StateAsync("blocatintretimp.it"));

        // Parola ceruta intr-o sesiune deschisa: la fel, cu sesiunile contului revocate.
        await UnlockAsync("blocatintretimp.it");
        stale = (await users.FindByNameAsync("blocatintretimp.it"))!;
        await LockAsync("blocatintretimp.it");
        Assert.Equal(PasswordCheck.LockedOut, await flow.CheckPasswordAsync(stale, AuthDatabase.UserPassword));
        Assert.Equal("5|1", await StateAsync("blocatintretimp.it"));

        // Codul corect din aplicatie, cu numaratoarea citita la zero.
        stale = (await users.FindByNameAsync("blocatintretimp2fa.it"))!;
        Assert.Equal(0, stale.AccessFailedCount);
        await LockAsync("blocatintretimp2fa.it");
        Assert.Equal(PasswordCheck.LockedOut, await flow.CheckAuthenticatorCodeAsync(stale, Totp.Compute(key, DateTimeOffset.UtcNow.AddSeconds(30))));
        Assert.Equal("5|1", await StateAsync("blocatintretimp2fa.it"));

        // Parola corecta a contului cu 2FA: SignInManager nu readuce la zero, deci blocarea se verifica pe contul recitit.
        await UnlockAsync("blocatintretimp2fa.it");
        stale = (await users.FindByNameAsync("blocatintretimp2fa.it"))!;
        await LockAsync("blocatintretimp2fa.it");
        Assert.True((await signIn.CheckPasswordSignInAsync(stale, AuthDatabase.UserPassword, lockoutOnFailure: true)).IsLockedOut);
        await UnlockAsync("blocatintretimp2fa.it");
        stale = (await users.FindByNameAsync("blocatintretimp2fa.it"))!;
        await LockAsync("blocatintretimp2fa.it");
        Assert.Equal(PasswordCheck.LockedOut, await flow.CheckPasswordAsync(stale, AuthDatabase.UserPassword));
        Assert.Equal("5|1", await StateAsync("blocatintretimp2fa.it"));

        // Fara blocare, parola corecta trece si readuce la zero.
        await database.ExecuteAsync("UPDATE ids.UserAccount SET AccessFailedCount = 2, LockoutEndAt = NULL WHERE UserName = N'blocatintretimp.it';");
        stale = (await users.FindByNameAsync("blocatintretimp.it"))!;
        Assert.True((await signIn.CheckPasswordSignInAsync(stale, AuthDatabase.UserPassword, lockoutOnFailure: true)).Succeeded);
        Assert.Equal("0|0", await StateAsync("blocatintretimp.it"));
    }

    [Fact]
    [Trait("Criteriu", "02.01-A20")]
    public async Task Second_sign_in_step_with_a_correct_code_does_not_open_an_account_locked_during_the_request()
    {
        await using var host = await TestHost.StartAsync(database.ConnectionString);
        var browser = host.Browser();
        await browser.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = "blocatpasul2.it", ["Password"] = AuthDatabase.UserPassword });
        var key = await SharedKeyAsync(browser);
        var enabled = await browser.PostFormAsync("/account/2fa", "/account/2fa",
            new() { ["Password"] = AuthDatabase.UserPassword, ["Code"] = Totp.Compute(key, DateTimeOffset.UtcNow) });
        var codes = Regex.Matches(await enabled.Content.ReadAsStringAsync(Ct), "<span>([A-Z0-9-]{8,})</span>").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(10, codes.Count);
        await browser.PostFormAsync("/account/logout", "/account/password", []);
        const string state = "SELECT CONCAT(AccessFailedCount, '|', IIF(LockoutEndAt > SYSUTCDATETIME(), 1, 0)) FROM ids.UserAccount WHERE UserName = N'blocatpasul2.it';";
        const string lockAccount = """
            UPDATE a SET AccessFailedCount = 5, LockoutEndAt = DATEADD(minute, 15, SYSUTCDATETIME()), ConcurrencyStamp = CONVERT(nvarchar(36), NEWID())
            FROM ids.UserAccount a JOIN inserted i ON i.{0} = a.Id WHERE a.UserName = N'blocatpasul2.it';
            """;
        const string unused = """
            SELECT COUNT(*) FROM ids.UserRecoveryCode r JOIN ids.UserAccount a ON a.Id = r.UserAccountId WHERE a.UserName = N'blocatpasul2.it' AND r.UsedAt IS NULL;
            """;

        // Alte cereri blocheaza contul in timpul cererii, intre citirea contului si readucerea incercarilor la zero (R140): triggerul de test
        // ruleaza la retinerea codului din aplicatie, respectiv la consumarea codului de rezerva.
        await browser.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = "blocatpasul2.it", ["Password"] = AuthDatabase.UserPassword });
        await database.ExecuteAsync("CREATE TRIGGER ids.trg_TestR140_Step ON ids.UserAccount AFTER UPDATE AS IF UPDATE(LastAuthenticatorStep) "
            + lockAccount.Replace("{0}", "Id", StringComparison.Ordinal));
        try
        {
            var page = await browser.PostFormAsync("/account/login-2fa", "/account/login-2fa", new() { ["Code"] = Totp.Compute(key, DateTimeOffset.UtcNow.AddSeconds(30)) });
            Assert.Contains("blocat", await page.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
            Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/core/me")).StatusCode);
            Assert.Equal("5|1", await database.ScalarAsync<string>(state));
        }
        finally
        {
            await database.ExecuteAsync("DROP TRIGGER ids.trg_TestR140_Step;");
        }

        await database.ExecuteAsync("UPDATE ids.UserAccount SET AccessFailedCount = 0, LockoutEndAt = NULL WHERE UserName = N'blocatpasul2.it';");
        await browser.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = "blocatpasul2.it", ["Password"] = AuthDatabase.UserPassword });
        await database.ExecuteAsync("CREATE TRIGGER ids.trg_TestR140_Recovery ON ids.UserRecoveryCode AFTER UPDATE AS "
            + lockAccount.Replace("{0}", "UserAccountId", StringComparison.Ordinal));
        try
        {
            const string recovery = "/account/login-2fa?UseRecoveryCode=true";
            var page = await browser.PostFormAsync(recovery, recovery, new() { ["Code"] = codes[0], ["UseRecoveryCode"] = "true" });
            Assert.Contains("blocat", await page.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
            Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/core/me")).StatusCode);
            // Codul corect nu se mai numara ca incercare gresita si, fiindca nu a deschis nimic, ramane nefolosit (R170).
            Assert.Equal("5|1", await database.ScalarAsync<string>(state));
            Assert.Equal(10, await database.ScalarAsync<int>(unused));
        }
        finally
        {
            await database.ExecuteAsync("DROP TRIGGER ids.trg_TestR140_Recovery;");
        }

        // Sesiunea nu se poate deschide (eroare dupa consumarea codului): nimeni nu a intrat, deci codul ramane nefolosit (R170).
        await database.ExecuteAsync("UPDATE ids.UserAccount SET AccessFailedCount = 0, LockoutEndAt = NULL WHERE UserName = N'blocatpasul2.it';");
        await browser.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = "blocatpasul2.it", ["Password"] = AuthDatabase.UserPassword });
        await database.ExecuteAsync("CREATE TRIGGER ids.trg_TestR170_Session ON ids.UserSession AFTER INSERT AS THROW 59999, N'Sesiune refuzata in test.', 1;");
        try
        {
            const string recovery = "/account/login-2fa?UseRecoveryCode=true";
            var failed = await browser.PostFormAsync(recovery, recovery, new() { ["Code"] = codes[0], ["UseRecoveryCode"] = "true" });
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/core/me")).StatusCode);
            Assert.Equal(10, await database.ScalarAsync<int>(unused));
        }
        finally
        {
            await database.ExecuteAsync("DROP TRIGGER ids.trg_TestR170_Session;");
        }

        // Contul doar schimbat in timpul cererii (o incercare gresita din alta parte), nu blocat: acelasi cod intra si abia acum se consuma (R170).
        await database.ExecuteAsync("""
            CREATE TRIGGER ids.trg_TestR170_Changed ON ids.UserRecoveryCode AFTER UPDATE AS
            UPDATE a SET AccessFailedCount = 1, ConcurrencyStamp = CONVERT(nvarchar(36), NEWID()) FROM ids.UserAccount a JOIN inserted i ON i.UserAccountId = a.Id;
            """);
        try
        {
            const string recovery = "/account/login-2fa?UseRecoveryCode=true";
            var entered = await browser.PostFormAsync(recovery, recovery, new() { ["Code"] = codes[0], ["UseRecoveryCode"] = "true" });
            Assert.Equal("/", entered.Headers.Location?.OriginalString);
            Assert.Equal("0|0", await database.ScalarAsync<string>(state));
            Assert.Equal(9, await database.ScalarAsync<int>(unused));
        }
        finally
        {
            await database.ExecuteAsync("DROP TRIGGER ids.trg_TestR170_Changed;");
        }
    }

    [Fact]
    [Trait("Criteriu", "02.01-11.2")]
    public async Task The_app_key_shown_is_always_the_saved_one()
    {
        await using var host = await TestHost.StartAsync(database.ConnectionString);
        await using var scope = host.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        var users = scope.ServiceProvider.GetRequiredService<UserManager<UserAccount>>();
        var flow = scope.ServiceProvider.GetRequiredService<AccountFlow>();
        async Task<UserAccount> ReadAsync() => (await users.FindByNameAsync("cheie2fa.it"))!;
        async Task<string?> SavedKeyAsync() => await users.GetAuthenticatorKeyAsync(await ReadAsync());
        static string? Shown(AuthenticatorSetup? setup) => setup?.SharedKey.Replace(" ", string.Empty, StringComparison.Ordinal);

        // Contul scris de alta cerere intre citirea lui si crearea cheii (R168): crearea se reia, iar cheia aratata e cea salvata.
        var first = await ReadAsync();
        var second = await ReadAsync();
        var third = await ReadAsync();
        await database.ExecuteAsync("UPDATE ids.UserAccount SET AccessFailedCount = 1, ConcurrencyStamp = CONVERT(nvarchar(36), NEWID()) WHERE UserName = N'cheie2fa.it';");
        var key = Shown(await flow.AuthenticatorSetupAsync(first));
        Assert.False(string.IsNullOrEmpty(key));
        Assert.Equal(key, await SavedKeyAsync());

        // Cheia creata intre timp de alta cerere se arata aceeasi, nu una noua peste ea.
        Assert.Equal(key, Shown(await flow.AuthenticatorSetupAsync(second)));
        Assert.Equal(key, await SavedKeyAsync());

        // 2FA activat intre timp: cheia nu se mai arata.
        await database.ExecuteAsync("UPDATE ids.UserAccount SET TwoFactorEnabled = 1, ConcurrencyStamp = CONVERT(nvarchar(36), NEWID()) WHERE UserName = N'cheie2fa.it';");
        Assert.Null(await flow.AuthenticatorSetupAsync(third));
        Assert.True(third.TwoFactorEnabled);
        Assert.Equal(key, await SavedKeyAsync());
    }

    [Fact]
    [Trait("Criteriu", "02.01-11.2")]
    public async Task A_2fa_change_refused_by_a_concurrent_write_answers_409_and_the_page_says_so()
    {
        await using var host = await TestHost.StartAsync(database.ConnectionString);
        var (browser, post, key) = await OpenTwoFactorAsync(host, "schimbat2fa.it");
        const string password = AuthDatabase.UserPassword;
        const string enabled = "SELECT CAST(TwoFactorEnabled AS int) FROM ids.UserAccount WHERE UserName = N'schimbat2fa.it';";
        const string changedMeanwhile = "Contul a fost modificat între timp; reîncercați.";
        var start = DateTimeOffset.UtcNow;
        string Code(int step) => Totp.Compute(key, start.AddSeconds(30 * step));
        Task FailedOnceAsync() => database.ExecuteAsync("UPDATE ids.UserAccount SET AccessFailedCount = 1 WHERE UserName = N'schimbat2fa.it';");

        // Alta cerere scrie contul dupa ce codul corect a readus incercarile la zero si inainte de scrierea ceruta (R139, R169).
        await database.ExecuteAsync("""
            CREATE TRIGGER ids.trg_TestR169_Changed ON ids.UserAccount AFTER UPDATE AS
            IF UPDATE(AccessFailedCount)
                UPDATE a SET ConcurrencyStamp = CONVERT(nvarchar(36), NEWID())
                FROM ids.UserAccount a JOIN inserted i ON i.Id = a.Id JOIN deleted d ON d.Id = a.Id
                WHERE a.UserName = N'schimbat2fa.it' AND d.AccessFailedCount > 0 AND i.AccessFailedCount = 0;
            """);
        try
        {
            await FailedOnceAsync();
            Assert.Equal((HttpStatusCode.Conflict, TwoFactorApi.AccountChanged), await post("enable", new { password, code = Code(-1) }));
            await FailedOnceAsync();
            var page = await browser.PostFormAsync("/account/2fa", "/account/2fa", new() { ["Password"] = password, ["Code"] = Code(0) });
            Assert.Contains(changedMeanwhile, WebUtility.HtmlDecode(await page.Content.ReadAsStringAsync(Ct)), StringComparison.Ordinal);
            Assert.Equal(0, await database.ScalarAsync<int>(enabled));

            // Fara incercari de readus la zero nu se intercaleaza nimic: activarea trece, apoi dezactivarea e refuzata la fel.
            Assert.Equal((HttpStatusCode.OK, null), await post("enable", new { password, code = Code(1) }));
            await FailedOnceAsync();
            Assert.Equal((HttpStatusCode.Conflict, TwoFactorApi.AccountChanged), await post("disable", new { password, code = Code(2) }));
            Assert.Equal(1, await database.ScalarAsync<int>(enabled));
        }
        finally
        {
            await database.ExecuteAsync("DROP TRIGGER ids.trg_TestR169_Changed;");
        }
    }

    [Fact]
    [Trait("Criteriu", "02.01-A20")]
    public async Task Simultaneous_wrong_passwords_are_all_counted_and_announce_the_lock_once()
    {
        await using var host = await TestHost.StartAsync(database.ConnectionString);
        const string failed = "SELECT AccessFailedCount FROM ids.UserAccount WHERE UserName = N'simultan.it';";
        Task<HttpResponseMessage[]> TryAsync(int count) => Task.WhenAll(Enumerable.Range(1, count).Select(n => host.Browser().PostFormAsync("/account/login", "/account/login",
            new() { ["UserName"] = "simultan.it", ["Password"] = "Gresita#" + n + "xyz" })));

        await TryAsync(4);
        Assert.Equal(4, await database.ScalarAsync<int>(failed));

        await TryAsync(8);
        Assert.Equal(1, await database.ScalarAsync<int>("SELECT COUNT(*) FROM ids.UserAccount WHERE UserName = N'simultan.it' AND LockoutEndAt > SYSUTCDATETIME();"));
        Assert.Equal(12, await database.ScalarAsync<int>("SELECT COUNT(*) FROM core.LoginEvent WHERE UserName = N'simultan.it' AND Success = 0;"));
        Assert.Equal(1, await database.ScalarAsync<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType = N'Erp.Core.Contracts.UtilizatorBlocat' AND JSON_VALUE(Payload, '$.userName') = N'simultan.it';"));
    }

    [Fact]
    [Trait("Criteriu", "02.01-11.2")]
    public async Task Wrong_app_codes_for_new_recovery_codes_lock_the_account()
    {
        await using var host = await TestHost.StartAsync(database.ConnectionString, validateEveryRequest: true);
        var (browser, post, key) = await OpenTwoFactorAsync(host, "blocarecoduri.it");
        const string password = AuthDatabase.UserPassword;
        Assert.Equal((HttpStatusCode.OK, null), await post("enable", new { password, code = Totp.Compute(key, DateTimeOffset.UtcNow) }));

        var wrong = WrongCodes(key, 5);
        foreach (var code in wrong.Take(4))
        {
            Assert.Equal((HttpStatusCode.BadRequest, TwoFactorApi.InvalidCode), await post("recovery-codes", new { password, code }));
        }

        Assert.Equal((HttpStatusCode.Unauthorized, TwoFactorApi.LockedOut), await post("recovery-codes", new { password, code = wrong[4] }));
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/core/me")).StatusCode);
        Assert.Equal(1, await database.ScalarAsync<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType = N'Erp.Core.Contracts.UtilizatorBlocat' AND JSON_VALUE(Payload, '$.userName') = N'blocarecoduri.it';"));
    }

    [Fact]
    [Trait("Criteriu", "02.01-A20")]
    public async Task Wrong_recovery_codes_at_sign_in_lock_the_account()
    {
        await using var host = await TestHost.StartAsync(database.ConnectionString);
        var browser = host.Browser();
        await browser.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = "rezervagresit.it", ["Password"] = AuthDatabase.UserPassword });
        var key = await SharedKeyAsync(browser);
        var enabled = await browser.PostFormAsync("/account/2fa", "/account/2fa",
            new() { ["Password"] = AuthDatabase.UserPassword, ["Code"] = Totp.Compute(key, DateTimeOffset.UtcNow) });
        var codes = Regex.Matches(await enabled.Content.ReadAsStringAsync(Ct), "<span>([A-Z0-9-]{8,})</span>").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(10, codes.Count);
        await browser.PostFormAsync("/account/logout", "/account/password", []);
        await browser.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = "rezervagresit.it", ["Password"] = AuthDatabase.UserPassword });

        const string recovery = "/account/login-2fa?UseRecoveryCode=true";
        var last = string.Empty;
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            Assert.DoesNotContain("blocat", last, StringComparison.Ordinal);
            var refused = await browser.PostFormAsync(recovery, recovery, new() { ["Code"] = "AAAAA-0000" + attempt, ["UseRecoveryCode"] = "true" });
            last = await refused.Content.ReadAsStringAsync(Ct);
        }

        Assert.Contains("blocat", last, StringComparison.Ordinal);
        // Contul blocat nu intra nici cu un cod de rezerva bun.
        var good = await browser.PostFormAsync(recovery, recovery, new() { ["Code"] = codes[0], ["UseRecoveryCode"] = "true" });
        Assert.Contains("blocat", await good.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(1, await database.ScalarAsync<int>("SELECT COUNT(*) FROM ids.UserAccount WHERE UserName = N'rezervagresit.it' AND LockoutEndAt > SYSUTCDATETIME();"));
        Assert.Equal(1, await database.ScalarAsync<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType = N'Erp.Core.Contracts.UtilizatorBlocat' AND JSON_VALUE(Payload, '$.userName') = N'rezervagresit.it';"));
    }

    /// <summary>NET-23: scrierea unui cont fara utilizator in Nucleu nu se pune pe seama utilizatorului 1.</summary>
    [Fact]
    [Trait("Criteriu", "02.01-11.2")]
    public async Task An_account_without_a_core_user_is_not_signed_as_user_1()
    {
        await database.ExecuteAsync("UPDATE ids.UserAccount SET SubjectId = NEWID(), ModifiedBy = NULL, ModifiedAt = NULL WHERE UserName = N'faranucleu.it';");
        await using var host = await TestHost.StartAsync(database.ConnectionString);
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<UserAccount>>();
            var account = await users.FindByNameAsync("faranucleu.it");
            Assert.Null(account!.CoreUserId);
            Assert.True((await users.AccessFailedAsync(account)).Succeeded);
        }

        Assert.Equal(1, await database.ScalarAsync<int>("SELECT AccessFailedCount FROM ids.UserAccount WHERE UserName = N'faranucleu.it';"));
        Assert.Equal(1, await database.ScalarAsync<int>("SELECT COUNT(*) FROM ids.UserAccount WHERE UserName = N'faranucleu.it' AND ModifiedBy IS NULL AND ModifiedAt IS NOT NULL;"));
    }

    [Fact]
    [Trait("Criteriu", "02.01-11.2")]
    public async Task The_2fa_page_sends_a_locked_account_to_sign_in()
    {
        await using var host = await TestHost.StartAsync(database.ConnectionString, validateEveryRequest: true);
        var (browser, _, key) = await OpenTwoFactorAsync(host, "pagina2fa.it");
        var wrong = WrongCodes(key, 5);
        foreach (var code in wrong.Take(4))
        {
            var refused = await browser.PostFormAsync("/account/2fa", "/account/2fa", new() { ["Password"] = AuthDatabase.UserPassword, ["Code"] = code });
            Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
        }

        var locked = await browser.PostFormAsync("/account/2fa", "/account/2fa", new() { ["Password"] = AuthDatabase.UserPassword, ["Code"] = wrong[4] });
        Assert.Equal("/account/login?Message=locked", locked.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/core/me")).StatusCode);
    }

    [Fact]
    [Trait("Criteriu", "02.01-11.2")]
    public async Task Wrong_current_passwords_on_the_password_page_lock_the_account_and_close_the_session()
    {
        await using var host = await TestHost.StartAsync(database.ConnectionString, validateEveryRequest: true);
        var browser = host.Browser();
        await browser.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = "parolacurenta.it", ["Password"] = AuthDatabase.UserPassword });

        Task<HttpResponseMessage> ChangeAsync(string current) => browser.PostFormAsync("/account/password", "/account/password",
            new() { ["CurrentPassword"] = current, ["NewPassword"] = "Alta#Parola2026", ["ConfirmPassword"] = "Alta#Parola2026" });

        for (var attempt = 1; attempt < 5; attempt++)
        {
            var wrong = await ChangeAsync("Gresita#" + attempt + "xyz");
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
            Assert.Contains("Parola curentă nu este corectă.", await wrong.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        var locked = await ChangeAsync("Gresita#5xyz");
        Assert.Equal("/account/login?Message=locked", locked.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/core/me")).StatusCode);
        Assert.Equal(0, await database.ScalarAsync<int>("SELECT COUNT(*) FROM ids.UserSession s JOIN ids.UserAccount a ON a.Id = s.UserAccountId WHERE a.UserName = N'parolacurenta.it' AND s.RevokedAt IS NULL;"));
        Assert.Equal(1, await database.ScalarAsync<int>("SELECT COUNT(*) FROM ids.UserAccount WHERE UserName = N'parolacurenta.it' AND LockoutEndAt > SYSUTCDATETIME();"));
        Assert.Equal(1, await database.ScalarAsync<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType = N'Erp.Core.Contracts.UtilizatorBlocat' AND JSON_VALUE(Payload, '$.userName') = N'parolacurenta.it';"));

        var message = await (await browser.GetAsync("/account/login?Message=locked")).Content.ReadAsStringAsync(Ct);
        Assert.Contains("sesiunile au fost închise", message, StringComparison.Ordinal);
        var relogin = await browser.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = "parolacurenta.it", ["Password"] = AuthDatabase.UserPassword });
        Assert.Matches(@"Reîncercați peste (un minut|\d+ minute|\d+ de minute) sau", await relogin.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Revoked_session_and_deactivated_user_lose_access()
    {
        await using var host = await TestHost.StartAsync(database.ConnectionString, validateEveryRequest: true);
        var browser = host.Browser();
        await browser.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = "revocat.it", ["Password"] = AuthDatabase.UserPassword });
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/core/me")).StatusCode);

        await database.ExecuteAsync("UPDATE s SET RevokedAt = SYSUTCDATETIME() FROM ids.UserSession s JOIN ids.UserAccount a ON a.Id = s.UserAccountId WHERE a.UserName = N'revocat.it';");
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/core/me")).StatusCode);

        var inactive = host.Browser();
        await inactive.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = "inactiv.it", ["Password"] = AuthDatabase.UserPassword });
        Assert.Equal(HttpStatusCode.OK, (await inactive.GetAsync("/api/core/me")).StatusCode);
        await database.ExecuteAsync("UPDATE core.[User] SET IsActive = 0 WHERE UserName = N'inactiv.it';");
        Assert.Equal(HttpStatusCode.Unauthorized, (await inactive.GetAsync("/api/core/me")).StatusCode);

        var refused = await host.Browser().PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = "inactiv.it", ["Password"] = AuthDatabase.UserPassword });
        Assert.Contains("Contul nu este activ", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Criteriu", "02.01-11.2")]
    public async Task Account_page_opened_from_another_site_reloads_from_the_same_site_without_new_cookies()
    {
        await using var host = await TestHost.StartAsync(database.ConnectionString);
        var browser = host.Browser();

        static HttpRequestMessage Navigate(HttpMethod method, string path, string? site)
        {
            var request = new HttpRequestMessage(method, path);
            if (site is not null)
            {
                request.Headers.Add("Sec-Fetch-Site", site);
                request.Headers.Add("Sec-Fetch-Mode", "navigate");
            }

            return request;
        }

        // De pe alt site: pagina minima, fara formular si fara cookie-uri (antiforgery-ul sesiunii ramane), reincarcata de pe acelasi site.
        var crossSite = await browser.SendAsync(Navigate(HttpMethod.Get, "/account/login?returnUrl=%2Fvanzari%3Fa%3D1%26b%3D2", "cross-site"));
        var html = await crossSite.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, crossSite.StatusCode);
        Assert.False(crossSite.Headers.Contains("Set-Cookie"));
        Assert.Equal("no-store", crossSite.Headers.CacheControl?.ToString());
        Assert.Contains("<script>var h = location.hash; location.replace(h ? location.pathname + location.search + (location.search ? \"&\" : \"?\") + \"open=1\" + h : location.href);</script>", html, StringComparison.Ordinal);
        Assert.Contains("<a href=\"/account/login?returnUrl=%2Fvanzari%3Fa%3D1%26b%3D2\">Continuă</a>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("__RequestVerificationToken", html, StringComparison.Ordinal);

        // De pe acelasi site, din bara de adrese sau fara antetele Sec-Fetch (health-check-ul installer-ului): pagina obisnuita.
        foreach (var site in new[] { "same-origin", "none", null })
        {
            var page = await browser.SendAsync(Navigate(HttpMethod.Get, "/account/login", site));
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            Assert.Contains("__RequestVerificationToken", await page.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        // Numai navigarile GET spre /account: un POST de pe alt site ajunge la verificarea antiforgery, iar aplicatia raspunde ca inainte.
        var post = Navigate(HttpMethod.Post, "/account/login", "cross-site");
        post.Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["UserName"] = "administrator", ["Password"] = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.SendAsync(post)).StatusCode);
        Assert.Equal("<html><body>ERP</body></html>", await (await browser.SendAsync(Navigate(HttpMethod.Get, "/", "cross-site"))).Content.ReadAsStringAsync(Ct));
    }
}

/// <summary>Aplicatia de test: aceleasi servicii si aceeasi ordine a middleware-urilor ca Erp.Host.</summary>
internal sealed class TestHost(WebApplication app) : IAsyncDisposable
{
    public static async Task<TestHost> StartAsync(string connectionString, bool validateEveryRequest = false, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Erp:Instance"] = "IT" });
        configure?.Invoke(builder);
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddErpMediator();
        builder.Services.AddCoreInfrastructure(connectionString, new LicenseOptions(Development: true));
        builder.Services.AddErpApi();
        builder.Services.AddErpAuth(builder.Configuration);
        if (validateEveryRequest)
        {
            builder.Services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.Zero);
        }

        var app = builder.Build();
        app.UseAuthentication();
        app.UseErpApi();
        app.UseErpAccountGate();
        app.MapCoreApi();
        app.MapErpAuth();
        app.MapGet("/", () => Results.Content("<html><body>ERP</body></html>", "text/html"));
        app.MapPost("/api/test/echo", () => Results.NoContent()).RequireAuthorization();
        await app.StartAsync(TestContext.Current.CancellationToken);
        return new TestHost(app);
    }

    public IServiceProvider Services => app.Services;

    public Browser Browser() => new(app.GetTestServer());

    public ValueTask DisposeAsync() => app.DisposeAsync();
}

/// <summary>Un „browser” minimal: cookie-uri, fara redirectari automate, formulare cu token antiforgery.</summary>
internal sealed class Browser
{
    private static readonly Uri Origin = new("https://localhost");
    private readonly CookieContainer cookies = new();
    private readonly HttpClient client;

    public Browser(TestServer server)
    {
        client = new HttpClient(new CookieHandler(cookies) { InnerHandler = server.CreateHandler() }) { BaseAddress = Origin };
    }

    public Task<HttpResponseMessage> GetAsync(string path) => client.GetAsync(path, TestContext.Current.CancellationToken);

    public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request) => client.SendAsync(request, TestContext.Current.CancellationToken);

    public string Cookie(string name) => cookies.GetCookies(Origin)[name]?.Value ?? throw new InvalidOperationException($"Cookie-ul {name} lipsește.");

    /// <summary>Incarca pagina formularului (tokenul antiforgery), apoi trimite formularul.</summary>
    public async Task<HttpResponseMessage> PostFormAsync(string action, string formPage, Dictionary<string, string> fields)
    {
        var page = await (await GetAsync(formPage)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var token = Regex.Match(page, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        fields["__RequestVerificationToken"] = token;
        return await client.PostAsync(action, new FormUrlEncodedContent(fields), TestContext.Current.CancellationToken);
    }

    public async Task<string?> ProblemCodeAsync(string path, HttpStatusCode expected, HttpMethod? method = null)
    {
        using var response = await client.SendAsync(new HttpRequestMessage(method ?? HttpMethod.Get, path), TestContext.Current.CancellationToken);
        Assert.Equal(expected, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return body.RootElement.GetProperty("code").GetString();
    }

    private sealed class CookieHandler(CookieContainer jar) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = new Uri(Origin, request.RequestUri!);
            var header = jar.GetCookieHeader(uri);
            if (header.Length > 0)
            {
                request.Headers.Add("Cookie", header);
            }

            var response = await base.SendAsync(request, cancellationToken);
            if (response.Headers.TryGetValues("Set-Cookie", out var values))
            {
                foreach (var value in values)
                {
                    jar.SetCookies(uri, value);
                }
            }

            return response;
        }
    }
}

/// <summary>Codul TOTP (RFC 6238: HMAC-SHA1, pas de 30 s, 6 cifre), ca aplicatia de autentificare de pe telefon.</summary>
internal static class Totp
{
    public static string Compute(string base32Key, DateTimeOffset now)
    {
        var counter = BitConverter.GetBytes(now.ToUnixTimeSeconds() / 30);
        if (BitConverter.IsLittleEndian)
        {
            Array.Reverse(counter);
        }

#pragma warning disable CA5350 // RFC 6238 cere HMAC-SHA1, la fel ca aplicatiile de autentificare.
        var hash = HMACSHA1.HashData(FromBase32(base32Key), counter);
#pragma warning restore CA5350
        var offset = hash[^1] & 0x0f;
        var binary = ((hash[offset] & 0x7f) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (binary % 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
    }

    private static byte[] FromBase32(string text)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var output = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var c in text.TrimEnd('='))
        {
            buffer = (buffer << 5) | alphabet.IndexOf(c, StringComparison.Ordinal);
            bits += 5;
            if (bits >= 8)
            {
                output.Add((byte)(buffer >> (bits - 8)));
                bits -= 8;
            }
        }

        return [.. output];
    }
}
