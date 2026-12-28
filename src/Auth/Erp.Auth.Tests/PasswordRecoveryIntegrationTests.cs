using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using Erp.Core.Application.Settings;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure.Data;
using Erp.Core.Infrastructure.Messaging;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Auth.Tests;

/// <summary>
/// Recuperarea parolei prin e-mail (02.01, 11.2; R14), cap-coada pe SQL Server real: cererea, mesajul trimis de consumatorul Worker-ului, linkul din
/// el, parola noua si ce nu are voie sa arate sau sa trimita pagina.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
[Trait("Criteriu", "02.01-11.2")]
public sealed class PasswordRecoveryIntegrationTests(AuthDatabase database) : IClassFixture<AuthDatabase>
{
    private const string NewPassword = "Recuperata#2026";
    private const string SameAnswer = "Dacă datele corespund unui cont activ";

    private readonly Transport transport = new();
    private readonly CapturedLog log = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Link_from_the_email_sets_the_password_once_unlocks_the_account_and_closes_its_sessions()
    {
        await PrepareAsync("uitat.it");
        await using var host = await StartAsync();
        var open = host.Browser();
        Assert.Equal("/", (await LoginAsync(open, "uitat.it", AuthDatabase.UserPassword)).Headers.Location?.OriginalString);
        await database.ExecuteAsync("UPDATE ids.UserAccount SET AccessFailedCount = 3, LockoutEndAt = DATEADD(MINUTE, 15, SYSUTCDATETIME()) WHERE UserName = N'uitat.it'");

        // Adresa din cerere nu ajunge in link; cererea merge si cu e-mailul, fara diferenta de majuscule.
        await RequestAsync(host, "UITAT.IT@Exemplu.ro", forgedHost: "atacator.example");
        var stored = await database.ScalarAsync<string>("SELECT TOP (1) Body FROM core.EmailMessage WHERE ToAddress = N'uitat.it@exemplu.ro' ORDER BY Id DESC");
        Assert.DoesNotContain("/account/reset", stored, StringComparison.Ordinal);
        var mail = Assert.Single(await DeliverAsync(host, "uitat.it@exemplu.ro"));
        Assert.Contains("valabil 30 de minute", mail.Body, StringComparison.Ordinal);
        var link = Regex.Match(mail.Body, @"https://\S+").Value;
        Assert.StartsWith("https://erp.exemplu.ro/account/reset#s=", link, StringComparison.Ordinal);
        Assert.Equal(1, await database.ScalarAsync<int>(
            "SELECT COUNT(*) FROM core.EmailMessage WHERE ToAddress = N'uitat.it@exemplu.ro' AND Status = 2 AND Body = N'' AND BodyProtected = 1"));

        var browser = host.Browser();
        var opened = await browser.GetAsync("/account/reset");
        Assert.True(opened.Headers.CacheControl?.NoStore);
        Assert.Contains("<script src=\"/_content/Erp.Auth/reset-open.js\"></script>", await opened.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        var page = await OpenAsync(browser, link);
        Assert.True(page.Headers.CacheControl?.NoStore);
        Assert.Contains("Utilizator: uitat.it", await page.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        // O parola refuzata nu consuma linkul si nu schimba nimic.
        var reused = await ResetAsync(browser, link, AuthDatabase.UserPassword);
        Assert.Contains("diferită de ultimele 5", await reused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(3, await database.ScalarAsync<int>("SELECT AccessFailedCount FROM ids.UserAccount WHERE UserName = N'uitat.it'"));

        var changed = await ResetAsync(browser, link, NewPassword);
        Assert.Equal("/account/login?Message=changed", changed.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.Unauthorized, (await open.GetAsync("/api/core/me")).StatusCode);
        Assert.Equal(1, await database.ScalarAsync<int>(
            "SELECT COUNT(*) FROM ids.UserAccount WHERE UserName = N'uitat.it' AND AccessFailedCount = 0 AND LockoutEndAt IS NULL AND MustChangePassword = 0"));
        Assert.Equal("/", (await LoginAsync(browser, "uitat.it", NewPassword)).Headers.Location?.OriginalString);
        Assert.Contains("a fost schimbată", Assert.Single(await DeliverAsync(host, "uitat.it@exemplu.ro")).Body, StringComparison.Ordinal);

        // Linkul folosit nu mai merge, nici la citire, nici la trimiterea directa a formularului.
        var again = host.Browser();
        Assert.Contains("nu mai este valabil", await (await OpenAsync(again, link)).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await ResetAsync(again, link, "Alta#Parola2026")).StatusCode);
        Assert.Equal("/", (await LoginAsync(host.Browser(), "uitat.it", NewPassword)).Headers.Location?.OriginalString);
        Assert.Equal(["PasswordResetRequested", "PasswordResetDone"], await ReasonsAsync("uitat.it"));

        // Adresele cererilor sunt in jurnal, tokenul nu (SEC-02, NET-18).
        Assert.Contains(log.Messages, m => m.Contains("/account/reset", StringComparison.Ordinal));
        var token = Uri.UnescapeDataString(link[(link.IndexOf("&t=", StringComparison.Ordinal) + 3)..]);
        Assert.DoesNotContain(log.Messages, m => m.Contains(token, StringComparison.Ordinal) || m.Contains(Uri.EscapeDataString(token), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Two_factor_is_still_asked_after_the_password_was_recovered()
    {
        await PrepareAsync("cod2fa.it");
        await using var host = await StartAsync();
        var enrolled = host.Browser();
        await LoginAsync(enrolled, "cod2fa.it", AuthDatabase.UserPassword);
        Assert.Equal(HttpStatusCode.NoContent, (await enrolled.GetAsync("/api/antiforgery")).StatusCode);
        using (var status = JsonDocument.Parse(await (await enrolled.GetAsync("/api/account/two-factor")).Content.ReadAsStringAsync(Ct)))
        {
            var key = status.RootElement.GetProperty("sharedKey").GetString()!.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
            using var enable = new HttpRequestMessage(HttpMethod.Post, "/api/account/two-factor/enable")
            {
                Content = JsonContent.Create(new { password = AuthDatabase.UserPassword, code = Totp.Compute(key, DateTimeOffset.UtcNow) }),
            };
            enable.Headers.Add(AuthRegistration.AntiforgeryHeader, enrolled.Cookie(AuthRegistration.AntiforgeryRequestCookie));
            Assert.Equal(HttpStatusCode.OK, (await enrolled.SendAsync(enable)).StatusCode);
        }

        await RequestAsync(host, "cod2fa.it");
        var link = Regex.Match(Assert.Single(await DeliverAsync(host, "cod2fa.it@exemplu.ro")).Body, @"https://\S+").Value;
        // Linkul merge si in browserul in care exista deja o sesiune.
        var browser = enrolled;
        Assert.Contains("Utilizator: cod2fa.it", await (await OpenAsync(browser, link)).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal("/account/login?Message=changed", (await ResetAsync(browser, link, NewPassword)).Headers.Location?.OriginalString);
        Assert.StartsWith("/account/login-2fa", (await LoginAsync(browser, "cod2fa.it", NewPassword)).Headers.Location?.OriginalString, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, await database.ScalarAsync<int>("SELECT CAST(TwoFactorEnabled AS int) FROM ids.UserAccount WHERE UserName = N'cod2fa.it'"));
    }

    [Fact]
    public async Task Unknown_inactive_and_addressless_accounts_get_the_same_answer_and_no_email()
    {
        await PrepareAsync("concediat.it");
        await database.ExecuteAsync("UPDATE core.[User] SET IsActive = 0 WHERE UserName = N'concediat.it'");
        await using var host = await StartAsync();
        var before = await database.ScalarAsync<int>("SELECT COUNT(*) FROM core.EmailMessage");

        foreach (var account in new[] { "nu.exista", "concediat.it", "faraemail.it" })
        {
            await RequestAsync(host, account);
            Assert.Equal(["PasswordResetRefused"], await ReasonsAsync(account));
        }

        Assert.Equal(before, await database.ScalarAsync<int>("SELECT COUNT(*) FROM core.EmailMessage"));
    }

    [Fact]
    public async Task Installation_administrator_gets_an_email_without_a_link()
    {
        await PrepareAsync("administrator");
        await using var host = await StartAsync();
        await RequestAsync(host, "administrator");
        var mail = Assert.Single(await DeliverAsync(host, "administrator@exemplu.ro"));
        Assert.Contains("reset-admin", mail.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("https://", mail.Body, StringComparison.Ordinal);
        Assert.Equal(["PasswordResetRefused"], await ReasonsAsync("administrator"));

        // Nici un token emis inainte ca utilizatorul sa devina administrator nu mai schimba parola.
        await PrepareAsync("operator.it");
        await RequestAsync(host, "operator.it");
        var link = Regex.Match(Assert.Single(await DeliverAsync(host, "operator.it@exemplu.ro")).Body, @"https://\S+").Value;
        await database.ExecuteAsync("""
            INSERT INTO core.UserRoleAssignment (UserId, RoleId, CompanyId, CreatedBy)
            SELECT u.Id, r.Id, NULL, 1 FROM core.[User] AS u CROSS JOIN core.Role AS r WHERE u.UserName = N'operator.it' AND r.Code = N'ADMIN';
            """);
        Assert.Contains("nu mai este valabil", await (await OpenAsync(host.Browser(), link)).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_three_requests_per_hour_send_an_email_for_an_account()
    {
        await PrepareAsync("limita.it");
        await using var host = await StartAsync();
        for (var i = 0; i < 4; i++)
        {
            await RequestAsync(host, "limita.it");
        }

        Assert.Equal(3, (await DeliverAsync(host, "limita.it@exemplu.ro")).Count);
        Assert.Equal(["PasswordResetRequested", "PasswordResetRequested", "PasswordResetRequested", "PasswordResetLimited"], await ReasonsAsync("limita.it"));

        await database.ExecuteAsync("UPDATE ids.PasswordResetRequest SET RequestedAt = DATEADD(DAY, -2, RequestedAt)");
        await RequestAsync(host, "limita.it");
        Assert.Single(await DeliverAsync(host, "limita.it@exemplu.ro"));
        Assert.Equal(1, await database.ScalarAsync<int>(
            "SELECT COUNT(*) FROM ids.PasswordResetRequest AS r JOIN ids.UserAccount AS a ON a.Id = r.UserAccountId WHERE a.UserName = N'limita.it'"));
    }

    [Fact]
    public async Task Expired_link_is_refused_and_an_email_not_sent_in_time_is_dropped()
    {
        await PrepareAsync("parolacurenta.it");
        await using var host = await StartAsync(expired: true);
        await RequestAsync(host, "parolacurenta.it");
        // Linkul se citeste din mesajul criptat: expirat, el nu mai pleaca.
        var stored = await database.ScalarAsync<string>("SELECT TOP (1) Body FROM core.EmailMessage WHERE ToAddress = N'parolacurenta.it@exemplu.ro' ORDER BY Id DESC");
        var body = host.Services.GetRequiredService<IPayloadSigner>().Unprotect("EmailBody.v1", stored)!;
        await database.ExecuteAsync("UPDATE core.EmailMessage SET ExpiresAt = DATEADD(MINUTE, -1, SYSUTCDATETIME()) WHERE ToAddress = N'parolacurenta.it@exemplu.ro' AND Status = 1");
        Assert.Empty(await DeliverAsync(host, "parolacurenta.it@exemplu.ro"));
        Assert.Equal(1, await database.ScalarAsync<int>(
            "SELECT COUNT(*) FROM core.EmailMessage WHERE ToAddress = N'parolacurenta.it@exemplu.ro' AND Status = 3 AND Body = N'' AND LastError LIKE N'%expirat%'"));

        var link = Regex.Match(body, @"https://\S+").Value;
        Assert.Contains("nu mai este valabil", await (await OpenAsync(host.Browser(), link)).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Account_whose_address_cannot_receive_email_gets_the_same_answer()
    {
        // Fisa utilizatorului accepta „nume <adresa>”, iar trimiterea nu.
        await PrepareAsync("blocat.it");
        await database.ExecuteAsync("UPDATE ids.UserAccount SET Email = N'ion <ion@exemplu.ro>', NormalizedEmail = N'ION <ION@EXEMPLU.RO>' WHERE UserName = N'blocat.it'");
        await using var host = await StartAsync();
        await RequestAsync(host, "blocat.it");
        Assert.Equal(["PasswordResetRefused"], await ReasonsAsync("blocat.it"));
    }

    [Fact]
    public async Task Registering_a_request_for_a_missing_account_is_error_64004()
    {
        var error = await Assert.ThrowsAsync<SqlException>(() => database.ExecuteAsync("EXEC ids.usp_PasswordResetRequest_Register @UserAccountId = -1, @MaxPerHour = 3"));
        Assert.Equal(64004, error.Number);
    }

    [Fact]
    public async Task Without_an_smtp_server_or_a_public_address_the_page_sends_to_the_administrator()
    {
        await PrepareAsync("revocat.it");
        await using (var host = await StartAsync(origin: null))
        {
            await AssertUnavailableAsync(host);
        }

        await database.ExecuteAsync("UPDATE core.Setting SET Value = NULL WHERE [Key] = 'Smtp.Settings'");
        await using (var host = await StartAsync())
        {
            await AssertUnavailableAsync(host);
        }
    }

    private static async Task AssertUnavailableAsync(TestHost host)
    {
        var html = await (await host.Browser().GetAsync("/account/forgot")).Content.ReadAsStringAsync(Ct);
        Assert.Contains("cereți administratorului", html, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"Account\"", html, StringComparison.Ordinal);
    }

    private Task<TestHost> StartAsync(bool expired = false, string? origin = "https://erp.exemplu.ro") => TestHost.StartAsync(database.ConnectionString, validateEveryRequest: true,
        configure: builder =>
        {
            builder.Logging.SetMinimumLevel(LogLevel.Trace).AddProvider(log);
            builder.Configuration["Erp:PublicOrigin"] = origin;
            builder.Services.AddSingleton<IEmailTransport>(transport);
            if (expired)
            {
                builder.Services.PostConfigure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.Zero);
            }
        });

    /// <summary>Adresa contului si serverul SMTP al instalarii.</summary>
    private Task PrepareAsync(string userName) => database.ExecuteAsync("""
        UPDATE ids.UserAccount SET Email = @email, NormalizedEmail = UPPER(@email) WHERE UserName = @userName;
        DELETE FROM core.Setting WHERE [Key] = 'Smtp.Settings';
        INSERT INTO core.Setting (Scope, ScopeId, [Key], Value, CreatedBy) VALUES ('Installation', NULL, 'Smtp.Settings', @smtp, 1);
        """, new
    {
        userName,
        email = userName + "@exemplu.ro",
        smtp = SmtpSettings.Serialize(new SmtpOptions("mail.exemplu.ro", 587, SmtpSecurity.StartTls, null, "erp@exemplu.ro", null, null)),
    });

    private static async Task RequestAsync(TestHost host, string account, string? forgedHost = null)
    {
        var browser = host.Browser();
        var page = await (await browser.GetAsync("/account/forgot")).Content.ReadAsStringAsync(Ct);
        var token = Regex.Match(page, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        using var request = new HttpRequestMessage(HttpMethod.Post, "/account/forgot")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["Account"] = account, ["__RequestVerificationToken"] = token }),
        };
        request.Headers.Host = forgedHost;
        var html = await (await browser.SendAsync(request)).Content.ReadAsStringAsync(Ct);
        Assert.Contains(SameAnswer, html, StringComparison.Ordinal);
    }

    private static Task<HttpResponseMessage> LoginAsync(Browser browser, string userName, string password) =>
        browser.PostFormAsync("/account/login", "/account/login", new() { ["UserName"] = userName, ["Password"] = password });

    /// <summary>Ce face scriptul paginii: trimite prin POST partea de dupa # a linkului.</summary>
    private static Task<HttpResponseMessage> OpenAsync(Browser browser, string link) =>
        browser.PostFormAsync("/account/reset?handler=Open", "/account/reset", Fields(link));

    private static Task<HttpResponseMessage> ResetAsync(Browser browser, string link, string password)
    {
        var fields = Fields(link);
        fields["NewPassword"] = fields["ConfirmPassword"] = password;
        return browser.PostFormAsync("/account/reset", "/account/reset", fields);
    }

    private static Dictionary<string, string> Fields(string link)
    {
        var fragment = QueryHelpers.ParseQuery(new Uri(link).Fragment[1..]);
        return new() { ["s"] = fragment["s"].ToString(), ["t"] = fragment["t"].ToString() };
    }

    /// <summary>Trimite mesajele neplecate ale adresei cu consumatorul Worker-ului si intoarce ce a primit serverul de e-mail.</summary>
    private async Task<IReadOnlyList<OutgoingEmail>> DeliverAsync(TestHost host, string address)
    {
        transport.Sent.Clear();
        await using var connection = new SqlConnection(database.ConnectionString);
        var ids = (await connection.QueryAsync<int>("SELECT Id FROM core.EmailMessage WHERE ToAddress = @address AND Status = 1 ORDER BY Id", new { address })).ToList();
        foreach (var id in ids)
        {
            // Ca dispecerul (NET-22): consumatorul lucreaza in tranzactia scope-ului.
            await using var scope = host.Services.CreateAsyncScope();
            var unit = scope.ServiceProvider.GetRequiredService<Erp.Core.Application.Abstractions.IUnitOfWork>();
            await unit.BeginAsync(Ct);
            await ActivatorUtilities.CreateInstance<SendEmail>(scope.ServiceProvider, new OutboxConnection(database.ConnectionString)).HandleAsync(new EmailCerut(id), Ct);
            await unit.CommitAsync(Ct);
        }

        return [.. transport.Sent];
    }

    private async Task<IReadOnlyList<string>> ReasonsAsync(string userName)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        return (await connection.QueryAsync<string>("""
            SELECT e.FailureReason FROM core.LoginEvent AS e LEFT JOIN core.[User] AS u ON u.Id = e.UserId
            WHERE ISNULL(u.UserName, e.UserName) = @userName AND e.FailureReason LIKE 'PasswordReset%' ORDER BY e.Id
            """, new { userName })).ToList();
    }

    private sealed class CapturedLog : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Enqueue(formatter(state, exception));

        public void Dispose()
        {
        }
    }

    private sealed class Transport : IEmailTransport
    {
        public List<OutgoingEmail> Sent { get; } = [];

        public Task SendAsync(SmtpConnection connection, OutgoingEmail email, CancellationToken ct)
        {
            Sent.Add(email);
            return Task.CompletedTask;
        }
    }
}
