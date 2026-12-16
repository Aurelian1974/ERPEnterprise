using Dapper;
using Erp.Core.Application;
using Erp.Core.Application.Abstractions;
using Erp.Core.Application.Notifications;
using Erp.Core.Application.Users;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure;
using Erp.Core.Infrastructure.Licensing;
using Microsoft.AspNetCore.DataProtection;
using MediatR;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Core.Tests.Sql;

/// <summary>Baza ERP_IT_NOTIF_*: o firma, doi utilizatori cu rolul AUDITOR (unul fara email, unul cu preferinte proprii), unul dezactivat si unul strain.</summary>
public sealed class NotificationDatabase(SqlServerFixture sql) : IAsyncLifetime
{
    public string ConnectionString { get; private set; } = string.Empty;

    public int CompanyId { get; private set; }

    public IDataProtectionProvider DataProtection { get; } = new EphemeralDataProtectionProvider();

    public int Ana { get; private set; }

    public int Bogdan { get; private set; }

    public int Inactive { get; private set; }

    public int Outsider { get; private set; }

    public int Admin { get; private set; }

    public int Carmen { get; private set; }

    public int External { get; private set; }

    // Fiecare clasa care foloseste fixture-ul are instanta ei, in paralel: cu un nume fix, RESTORE ... REPLACE al unei clase
    // picea pe baza folosita de alta („Exclusive access could not be obtained”).
    private string databaseName = string.Empty;

    public async ValueTask InitializeAsync()
    {
        databaseName = $"ERP_IT_NOTIF_{Guid.NewGuid():N}"[..21].ToUpperInvariant();
        ConnectionString = await sql.CreateErpDatabaseAsync(databaseName, CancellationToken.None);
        await using var connection = new SqlConnection(ConnectionString);
        CompanyId = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Company (Code, Name, FiscalCode, VatPayer, VatOnCollection, TradeRegisterNo, Address, City, CountyCode, CountryCode,
                DefaultPrecisionPolicyId, IncludeInConsolidation, IsActive, CreatedBy)
            SELECT N'NFIRMA', N'Firma notificari', N'18547290', 1, 0, N'J40/1234/2015', N'Str. 1', N'București', N'B', 'RO', Id, 1, 1, 1
            FROM core.PrecisionPolicy WHERE Code = N'STANDARD';
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """);
        Ana = await AddUser(connection, "ana", "ana@exemplu.ro", null, true, true);
        // Bogdan nu are email si a oprit in aplicatie tipul obisnuit „Core.ImportCompleted”.
        Bogdan = await AddUser(connection, "bogdan", null,
            """{"version":1,"types":{"Core.ImportCompleted":{"inApp":false,"email":false,"emailMode":"DailyDigest"}}}""", true, true);
        Inactive = await AddUser(connection, "inactiv", "inactiv@exemplu.ro", null, false, true);
        Outsider = await AddUser(connection, "strain", "strain@exemplu.ro", null, true, false);
        Admin = await AddUser(connection, "admin.notif", "admin@exemplu.ro", null, true, false);
        await connection.ExecuteAsync("""
            INSERT INTO core.UserRoleAssignment (UserId, RoleId, CompanyId, CreatedBy)
            SELECT @Admin, Id, NULL, 1 FROM core.Role WHERE Code = N'ADMIN';
            """, new { Admin });
        // Carmen e responsabilul accesului extern si vrea rezumatul zilnic pe email pentru „Core.ExternalAccessExpiring”.
        Carmen = await AddUser(connection, "carmen", "carmen@exemplu.ro",
            """{"version":1,"types":{"Core.ExternalAccessExpiring":{"inApp":true,"email":true,"emailMode":"DailyDigest"}}}""", true, false);
        External = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.[User] (SubjectId, UserName, DisplayName, Email, IsActive, IsSystem, IsEmployee, SponsorUserId, AccessReason, ValidUntil, CreatedBy)
            VALUES (NEWID(), N'extern.audit', N'Auditor extern', N'extern@firma.ro', 1, 0, 0, @Carmen, N'Audit anual', '2026-12-16', 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Carmen });
    }

    public ValueTask DisposeAsync() => databaseName.Length == 0 ? ValueTask.CompletedTask : new(sql.DropTestDatabaseAsync(databaseName));

    private async Task<int> AddUser(SqlConnection connection, string name, string? email, string? preferences, bool active, bool withRole)
    {
        var id = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.[User] (SubjectId, UserName, DisplayName, Email, NotificationPreferences, IsActive, IsSystem, CreatedBy)
            VALUES (NEWID(), @name, @name, @email, @preferences, @active, 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { name, email, preferences, active });
        if (withRole)
        {
            await connection.ExecuteAsync("""
                INSERT INTO core.UserRoleAssignment (UserId, RoleId, CompanyId, CreatedBy)
                SELECT @id, Id, @CompanyId, 1 FROM core.Role WHERE Code = N'AUDITOR';
                """, new { id, CompanyId });
        }

        return id;
    }
}

/// <summary>
/// Notificarile (02.01, 4.7): scrise pentru utilizatorii dati sau pentru un rol, dupa preferintele fiecaruia (aplicatie, email imediat prin outbox sau
/// in rezumat), fara utilizatorii dezactivati sau straini rolului, idempotente pe cheia de deduplicare, vizibile doar proprietarului si in firma lui.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class NotificationIntegrationTests(NotificationDatabase database) : IClassFixture<NotificationDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Ziua fixa a testelor jobului (02.01, 4.7): 06.12.2026.</summary>
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 7, 0, 0, TimeSpan.Zero);

    private readonly FakeLicense license = new() { ValidUntil = new DateOnly(2099, 12, 31) };

    private ServiceProvider Services(int userId)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddErpMediator(typeof(NotificationIntegrationTests).Assembly);
        services.AddCoreInfrastructure(database.ConnectionString, new LicenseOptions(Development: true));
        services.AddSingleton(database.DataProtection);
        services.AddSingleton<ILicenseInfo>(license);
        services.AddSingleton<TimeProvider>(new FixedTime(Now));
        var context = new FakeContext { UserId = userId, CompanyId = database.CompanyId };
        context.Permissions.Add(CorePermissions.NotificationManageOwn);
        services.AddSingleton<ICurrentContext>(context);
        return services.BuildServiceProvider();
    }

    /// <summary>Un apel direct de serviciu, in tranzactia lui (cum il face un handler de modul).</summary>
    private async Task<T> InTransaction<T>(int userId, Func<IServiceProvider, Task<T>> action)
    {
        await using var provider = Services(userId);
        await using var scope = provider.CreateAsyncScope();
        var unit = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        await unit.BeginAsync(Ct);
        var result = await action(scope.ServiceProvider);
        await unit.CommitAsync(Ct);
        return result;
    }

    private async Task<T> Send<T>(int userId, IRequest<T> request)
    {
        await using var provider = Services(userId);
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request, Ct);
    }

    private Task<int> NotifyRole(string key, string type = "Core.LicenseExpiring") => InTransaction(database.Ana, sp => sp.GetRequiredService<INotificationService>()
        .NotifyRoleAsync(database.CompanyId, "AUDITOR", new NotificationDto(type, "Licența expiră", "În 30 de zile.", "/admin/licenta", DedupKey: key), Ct));

    private Task<NotificationListDto> List(int userId, bool unreadOnly = false) => Send(userId, new GetMyNotifications(unreadOnly));

    private async Task<T> Query<T>(string sql, object? parameters = null)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        return await connection.QuerySingleAsync<T>(sql, parameters);
    }

    [Fact]
    [Trait("Criteriu", "02.01-4.7")]
    public async Task A_role_notification_reaches_active_holders_per_their_preferences_and_critical_email_goes_through_the_outbox()
    {
        var created = await NotifyRole("licenta-1");

        // Ana si Bogdan au rolul; utilizatorul dezactivat si cel fara rol sunt omisi.
        Assert.Equal(2, created);
        Assert.Single((await List(database.Ana)).Items, i => i.TypeCode == "Core.LicenseExpiring");
        Assert.Single((await List(database.Bogdan)).Items, i => i.TypeCode == "Core.LicenseExpiring");
        Assert.Empty((await List(database.Inactive)).Items);
        Assert.Empty((await List(database.Outsider)).Items);

        // „Core.LicenseExpiring” e critic: email imediat doar pentru cine are adresa, in outbox, in aceeasi tranzactie.
        var mail = await Query<(string To, string Subject)>("SELECT ToAddress, Subject FROM core.EmailMessage WHERE EntityType = 'Notification' AND Subject = N'Licența expiră' AND ToAddress LIKE N'%@exemplu.ro'");
        Assert.Equal("ana@exemplu.ro", mail.To);
        Assert.Equal("Licența expiră", mail.Subject);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.EmailMessage WHERE EntityType = 'Notification' AND Subject = N'Licența expiră'"));
    }

    [Fact]
    [Trait("Criteriu", "02.01-4.7")]
    public async Task The_same_dedup_key_creates_nothing_the_second_time_and_a_user_who_turned_a_type_off_gets_no_row()
    {
        Assert.Equal(1, await NotifyRole("import-1", "Core.ImportCompleted"));
        Assert.Equal(0, await NotifyRole("import-1", "Core.ImportCompleted"));

        // Bogdan a oprit „Core.ImportCompleted” in aplicatie si nu are email: nu primeste nimic; Ana primeste.
        Assert.Single((await List(database.Ana)).Items, i => i.TypeCode == "Core.ImportCompleted" && i.Title == "Licența expiră");
        Assert.DoesNotContain((await List(database.Bogdan)).Items, i => i.TypeCode == "Core.ImportCompleted" && i.Title == "Licența expiră");
        // Tip obisnuit, email oprit implicit: fara email.
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM core.EmailMessage AS m JOIN core.Notification AS n ON n.Id = m.EntityId AND m.EntityType = 'Notification' WHERE n.TypeCode = 'Core.ImportCompleted' AND n.Title = N'Licența expiră'"));
    }

    [Fact]
    [Trait("Criteriu", "02.01-4.7")]
    public async Task The_fallback_role_is_used_only_when_the_role_has_no_active_user_not_when_its_notifications_were_already_created()
    {
        Task<int> Send(string role, string key) => InTransaction(database.Ana, sp => sp.GetRequiredService<INotificationService>().NotifyRoleOrFallbackAsync(
            database.CompanyId, role, "ADMIN", new NotificationDto("Core.ImportCompleted", "Rezervă", "Test.", DedupKey: key), Ct));
        Task<int> ForAdmin(string key) => Query<int>("SELECT COUNT(*) FROM core.Notification WHERE UserId = @user AND DedupKey = @key", new { user = database.Admin, key });

        // Rolul are utilizatori: primesc ei; a doua zi (aceeasi cheie) nu se creeaza nimic si Administratorul nu primeste nimic.
        Assert.True(await Send("AUDITOR", "fallback-1") >= 1);
        Assert.Equal(0, await Send("AUDITOR", "fallback-1"));
        Assert.Equal(0, await ForAdmin("fallback-1"));

        // Rol fara niciun utilizator: Administratorul primeste, o singura data.
        var empty = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        await Query<int>("INSERT INTO core.Role (Code, Name, IsSystem, CreatedBy) VALUES (@empty, N'Gol', 0, 1); SELECT 1;", new { empty });
        Assert.True(await Send(empty, "fallback-2") >= 1);
        Assert.Equal(0, await Send(empty, "fallback-2"));
        Assert.Equal(1, await ForAdmin("fallback-2"));
    }

    private Task<T> Runner<T>(Func<Erp.Core.Infrastructure.Notifications.CoreNotificationRunner, Task<T>> action) =>
        InTransaction(database.Admin, sp => action(sp.GetRequiredService<Erp.Core.Infrastructure.Notifications.CoreNotificationRunner>()));

    [Fact]
    [Trait("Criteriu", "02.01-4.7")]
    public async Task The_license_warning_goes_to_administrators_only_on_threshold_days_and_once_per_threshold()
    {
        license.ValidUntil = new DateOnly(2026, 12, 10);
        Assert.Equal(0, await Runner(r => r.NotifyLicenseExpiringAsync(Ct)));

        license.ValidUntil = new DateOnly(2026, 12, 13);
        Assert.Equal(1, await Runner(r => r.NotifyLicenseExpiringAsync(Ct)));
        Assert.Equal(0, await Runner(r => r.NotifyLicenseExpiringAsync(Ct)));
        Assert.Single((await List(database.Admin)).Items, i => i.Title == "Licența expiră în curând" && i.Body!.Contains("7 zile", StringComparison.Ordinal));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.EmailMessage WHERE ToAddress = N'admin@exemplu.ro' AND Subject = N'Licența expiră în curând'"));
    }

    [Fact]
    [Trait("Criteriu", "02.01-4.7")]
    public async Task External_access_expiry_goes_to_the_sponsor_the_digest_sends_one_email_and_read_notifications_are_purged_after_90_days()
    {
        Assert.Equal(1, await Runner(r => r.NotifyExternalAccessExpiringAsync(Ct)));
        Assert.Equal(0, await Runner(r => r.NotifyExternalAccessExpiringAsync(Ct)));
        var item = Assert.Single((await List(database.Carmen)).Items, i => i.TypeCode == "Core.ExternalAccessExpiring");
        Assert.Contains("16.12.2026", item.Body, StringComparison.Ordinal);

        // Carmen a ales rezumatul zilnic: nimic nu pleaca imediat, un singur email la rezumat, apoi randul trece in „trimis”.
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM core.EmailMessage WHERE ToAddress = N'carmen@exemplu.ro'"));
        Assert.Equal(1, await Runner(r => r.SendDigestAsync(Ct)));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.EmailMessage WHERE ToAddress = N'carmen@exemplu.ro' AND Subject = N'O notificare nouă'"));
        Assert.Equal(3, await Query<int>("SELECT CAST(EmailMode AS int) FROM core.Notification WHERE Id = @Id", new { item.Id }));
        Assert.Equal(0, await Runner(r => r.SendDigestAsync(Ct)));

        // Citita acum 100 de zile (dupa ceasul testului, nu al serverului SQL) se sterge; o notificare necitita ramane.
        await Send(database.Carmen, new MarkNotificationRead(item.Id));
        await Query<int>("UPDATE core.Notification SET ReadAt = DATEADD(day, -100, @Now) WHERE Id = @Id; SELECT 1", new { item.Id, Now = Now.UtcDateTime });
        var unread = await Query<long>("INSERT INTO core.Notification (UserId, TypeCode, Title) VALUES (@Carmen, 'Core.ImportCompleted', N'Necitită'); SELECT SCOPE_IDENTITY()",
            new { database.Carmen });
        Assert.True(await Runner(r => r.PurgeReadAsync(Ct)) >= 1);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM core.Notification WHERE Id = @Id", new { item.Id }));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Notification WHERE Id = @unread", new { unread }));
    }

    [Fact]
    [Trait("Criteriu", "02.01-4.6")]
    public async Task A_server_clock_more_than_two_minutes_off_sql_alerts_administrators_once_a_day()
    {
        // Ceasul testelor e fixat pe 06.12.2026, iar serverul SQL are ora reala: diferenta e de zile, deci alerta pleaca o singura data pe zi.
        var (skew, created) = await Runner(r => r.CheckClockAsync(Ct));
        Assert.True(skew.Duration() > TimeSpan.FromMinutes(2));
        Assert.Equal(1, created);
        Assert.Equal(0, (await Runner(r => r.CheckClockAsync(Ct))).Created);
        var alert = Assert.Single((await List(database.Admin)).Items, i => i.TypeCode == "Core.ClockSkew");
        Assert.Contains("NTP", alert.Body, StringComparison.Ordinal);

        var sql = new DateTime(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc);
        Assert.False(Erp.Core.Infrastructure.Notifications.CoreNotificationRunner.IsClockSkewed(sql.AddSeconds(119), sql));
        Assert.True(Erp.Core.Infrastructure.Notifications.CoreNotificationRunner.IsClockSkewed(sql.AddMinutes(-3), sql));
    }

    [Fact]
    [Trait("Criteriu", "02.01-4.7")]
    public async Task A_message_that_failed_for_good_is_reported_once_and_an_old_failure_is_not()
    {
        await Query<int>("""
            INSERT INTO core.Outbox (EventId, EventType, EventVersion, CorrelationId, Payload, OccurredAt, Status, Attempts, LastError)
            VALUES (NEWID(), N'Erp.Test.Recent', 1, NEWID(), N'{}', DATEADD(day, -1, @Now), 2, 5, N'x'),
                   (NEWID(), N'Erp.Test.Old', 1, NEWID(), N'{}', DATEADD(day, -30, @Now), 2, 5, N'x');
            SELECT 1
            """, new { Now = Now.UtcDateTime });
        Assert.Equal(1, await Runner(r => r.NotifyFailedOutboxAsync(7, Ct)));
        Assert.Equal(0, await Runner(r => r.NotifyFailedOutboxAsync(7, Ct)));
        var items = (await List(database.Admin)).Items;
        Assert.Contains(items, i => i.TypeCode == "Core.OutboxFailed" && i.Body!.Contains("Erp.Test.Recent", StringComparison.Ordinal));
        Assert.DoesNotContain(items, i => i.Body is not null && i.Body.Contains("Erp.Test.Old", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Criteriu", "02.01-4.7")]
    public async Task A_locked_account_event_notifies_administrators_once()
    {
        var evt = new UtilizatorBlocat(database.Bogdan, "bogdan", "10.0.0.5") { EventId = Guid.NewGuid() };
        for (var i = 0; i < 2; i++)
        {
            await InTransaction(database.Admin, async sp =>
            {
                await new Erp.Core.Infrastructure.Notifications.NotifyAccountLocked(sp.GetRequiredService<INotificationService>()).HandleAsync(evt, Ct);
                return 0;
            });
        }

        var locked = (await List(database.Admin)).Items.Where(i => i.TypeCode == "Core.AccountLocked" && i.Title == "Cont blocat: bogdan").ToList();
        Assert.Single(locked);
        Assert.DoesNotContain("10.0.0.5", locked[0].Body, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Criteriu", "02.01-4.7")]
    public async Task A_finished_import_notifies_whoever_started_it_once_per_state()
    {
        var id = await InTransaction(database.Ana, async sp =>
        {
            var jobs = sp.GetRequiredService<IImportJobs>();
            var job = await jobs.CreateAsync(new ImportJobDraft("Partner", "parteneri.xlsx", 5, 5, 0, 0, "{}", "{}"), Ct);
            await jobs.UpdateAsync(job, ImportStatus.Imported, 5, null, true, Ct);
            return job;
        });

        Assert.True(id > 0);
        Assert.Single((await List(database.Ana)).Items, i => i.Title == "Importul s-a încheiat" && i.Body == "5 rânduri importate.");
    }

    [Fact]
    [Trait("Criteriu", "02.01-4.7")]
    public async Task Reading_marks_only_the_owners_notifications_and_the_unread_count_follows()
    {
        await InTransaction(database.Ana, sp => sp.GetRequiredService<INotificationService>().NotifyUsersAsync([database.Ana, database.Bogdan],
            new NotificationDto("Core.ImportCompleted", "Import terminat", DedupKey: "import-citire"), Ct));
        var ana = await List(database.Ana, unreadOnly: true);
        var mine = ana.Items.First(i => i.Title == "Import terminat");
        var before = ana.Unread;

        // Bogdan nu poate citi notificarea Anei: 0 randuri, fara eroare.
        Assert.False(await Send(database.Bogdan, new MarkNotificationRead(mine.Id)));
        Assert.Equal(before, (await List(database.Ana)).Unread);

        Assert.True(await Send(database.Ana, new MarkNotificationRead(mine.Id)));
        Assert.Equal(before - 1, (await List(database.Ana)).Unread);
        Assert.False(await Send(database.Ana, new MarkNotificationRead(mine.Id)));

        await Send(database.Ana, new MarkAllNotificationsRead());
        Assert.Equal(0, (await List(database.Ana)).Unread);
        Assert.Empty((await List(database.Ana, unreadOnly: true)).Items);
    }
}

public sealed class NotificationDeliveryRulesTests
{
    [Theory]
    [InlineData(null, "Core.AccountLocked", true, true, (byte)1)]
    [InlineData(null, "Core.AccountLocked", false, true, (byte)0)]
    [InlineData(null, "Core.ImportCompleted", true, true, (byte)0)]
    [InlineData(null, "Fin.Necunoscut", true, true, (byte)0)]
    public void Defaults_send_critical_email_immediately_only_with_an_address(string? json, string type, bool hasEmail, bool inApp, byte mode)
    {
        Assert.Equal((inApp, mode), NotificationDelivery.Resolve(json, type, hasEmail));
    }

    [Fact]
    public void A_chosen_daily_digest_waits_for_the_digest_and_a_critical_type_cannot_leave_the_app()
    {
        const string json = """{"version":1,"types":{"Core.ImportCompleted":{"inApp":true,"email":true,"emailMode":"DailyDigest"},"Core.AccountLocked":{"inApp":false,"email":false,"emailMode":"Immediate"}}}""";
        Assert.Equal((true, NotificationDelivery.EmailDigestPending), NotificationDelivery.Resolve(json, "Core.ImportCompleted", true));
        Assert.True(NotificationDelivery.Resolve(json, "Core.AccountLocked", true).InApp);
    }
}

/// <summary>Ceas fix pentru testele joburilor.</summary>
public sealed class FixedTime(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
