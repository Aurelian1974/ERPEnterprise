using Dapper;
using Erp.Core.Application;
using Erp.Core.Application.Settings;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure;
using Erp.Core.Infrastructure.Licensing;
using Erp.Core.Infrastructure.Retention;
using MediatR;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Core.Tests.Sql;

/// <summary>
/// Retentia datelor tehnice (02.01, 4.9; PLAN-NUCLEU N2): duratele din setari, cu limite, si jobul zilnic care sterge in loturi numai ce a
/// depasit durata, fara mesajele nelivrate si fara notele lor inbox.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class RetentionIntegrationTests(NotificationDatabase database) : IClassFixture<NotificationDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateTimeOffset Now = new(2026, 12, 14, 2, 30, 0, TimeSpan.Zero);

    private ServiceProvider Services(params string[] without)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddErpMediator(typeof(RetentionIntegrationTests).Assembly);
        services.AddCoreInfrastructure(database.ConnectionString, new LicenseOptions(Development: true));
        services.AddSingleton(database.DataProtection);
        services.AddSingleton<ILicenseInfo>(new FakeLicense { ValidUntil = new DateOnly(2099, 12, 31) });
        services.AddSingleton<TimeProvider>(new FixedTime(Now));
        var context = new FakeContext { UserId = database.Admin, CompanyId = database.CompanyId };
        context.Permissions.Add(CorePermissions.SettingsManage);
        context.Permissions.ExceptWith(without);

        services.AddSingleton<ICurrentContext>(context);
        return services.BuildServiceProvider();
    }

    private async Task<T> Send<T>(IRequest<T> request, params string[] without)
    {
        await using var provider = Services(without);
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request, Ct);
    }

    private async Task<IReadOnlyList<RetentionStepResult>> Run()
    {
        await using var provider = Services();
        return await provider.GetRequiredService<RetentionRunner>().RunAsync(Ct);
    }

    private async Task<T> Query<T>(string sql, object? parameters = null)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        return await connection.QuerySingleAsync<T>(sql, parameters);
    }

    /// <summary>Scrie setarea direct, ca testele jobului sa nu depinda de ordinea fata de testul setarilor.</summary>
    private Task<int> SetPolicy(string json) => Query<int>("""
        MERGE core.Setting AS t
        USING (SELECT 'Retention.Policy' AS [Key]) AS s ON t.Scope = 'Installation' AND t.ScopeId IS NULL AND t.[Key] = s.[Key]
        WHEN MATCHED THEN UPDATE SET Value = @json
        WHEN NOT MATCHED THEN INSERT (Scope, ScopeId, [Key], Value, CreatedBy) VALUES ('Installation', NULL, s.[Key], @json, 1);
        SELECT 1;
        """, new { json });

    [Fact]
    [Trait("Criteriu", "02.01-4.9")]
    public async Task Retention_settings_default_to_section_4_9_are_saved_within_bounds_with_concurrency_and_need_the_settings_permission()
    {
        await Query<int>("DELETE FROM core.Setting WHERE Scope = 'Installation' AND [Key] = 'Retention.Policy'; SELECT 1;");
        var current = await Send(new GetRetentionSettings());
        Assert.Equal((30, 24, 365, 90, 30), (current.OutboxDays, current.IdempotencyHours, current.LoginEventDays, current.ReadNotificationDays,
            current.ReportAttachmentDays));
        Assert.Null(current.RowVersion);
        Assert.Equal(30, current.Defaults.OutboxDays);

        // Sub limite: outbox-ul sub 7 zile, cheile sub 24 de ore, jurnalul de autentificari sub un an.
        var invalid = await Assert.ThrowsAsync<ErpValidationException>(() => Send(new SaveRetentionSettings(3, 1, 100, 90, 30, null)));
        Assert.Contains("outboxDays", invalid.Errors.Keys);
        Assert.Contains("idempotencyHours", invalid.Errors.Keys);
        Assert.Contains("loginEventDays", invalid.Errors.Keys);

        var saved = await Send(new SaveRetentionSettings(60, 48, 730, 30, 14, null));
        var read = await Send(new GetRetentionSettings());
        Assert.Equal((60, 48, 730, 30, 14), (read.OutboxDays, read.IdempotencyHours, read.LoginEventDays, read.ReadNotificationDays, read.ReportAttachmentDays));
        Assert.Equal(48, await Query<int>("SELECT CAST(JSON_VALUE(Value, '$.idempotencyHours') AS int) FROM core.Setting WHERE Scope = 'Installation' AND [Key] = 'Retention.Policy'"));

        var stale = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveRetentionSettings(30, 24, 365, 90, 30, null)));
        Assert.Equal(CoreErrorCodes.ConcurrencyConflict, stale.Code);
        await Send(new SaveRetentionSettings(30, 24, 365, 90, 30, saved.RowVersion));

        var forbidden = await Assert.ThrowsAsync<ErpException>(() => Send(new GetRetentionSettings(), CorePermissions.SettingsManage));
        Assert.Equal(ErpErrorKind.Forbidden, forbidden.Kind);
    }

    [Fact]
    [Trait("Criteriu", "02.01-4.9")]
    public async Task Processed_outbox_and_its_inbox_notes_older_than_the_window_are_deleted_in_batches_and_undelivered_messages_stay()
    {
        await SetPolicy("""{"outboxDays":30}""");
        var marker = Guid.NewGuid().ToString("N")[..12];
        // 5.001 mesaje procesate acum 40 de zile (doua loturi), unul procesat acum 10 zile, unul esuat si unul in asteptare de acum 40 de zile.
        await Query<int>("""
            INSERT INTO core.Outbox (EventId, EventType, EventVersion, CorrelationId, Payload, OccurredAt, Status, ProcessedAt)
            SELECT TOP (5001) NEWID(), @type, 1, NEWID(), N'{}', DATEADD(day, -40, @now), 1, DATEADD(day, -40, @now)
            FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b;
            INSERT INTO core.Outbox (EventId, EventType, EventVersion, CorrelationId, Payload, OccurredAt, Status, ProcessedAt, Attempts, LastError)
            VALUES (NEWID(), @type + N'.recent', 1, NEWID(), N'{}', DATEADD(day, -10, @now), 1, DATEADD(day, -10, @now), 1, NULL),
                   (NEWID(), @type + N'.failed', 1, NEWID(), N'{}', DATEADD(day, -40, @now), 2, NULL, 10, N'eroare'),
                   (NEWID(), @type + N'.pending', 1, NEWID(), N'{}', DATEADD(day, -40, @now), 0, NULL, 0, NULL);
            -- Note inbox: a unui mesaj procesat vechi (se sterge), a celui esuat (ramane, reluarea nu repeta consumatorul), una recenta (ramane).
            INSERT INTO core.InboxProcessed (EventId, Consumer, ProcessedAt)
            SELECT TOP (1) EventId, @type, DATEADD(day, -40, @now) FROM core.Outbox WHERE EventType = @type
            UNION ALL SELECT EventId, @type, DATEADD(day, -40, @now) FROM core.Outbox WHERE EventType = @type + N'.failed'
            UNION ALL SELECT EventId, @type, DATEADD(day, -10, @now) FROM core.Outbox WHERE EventType = @type + N'.recent';
            SELECT 1;
            """, new { type = "Test.Retention." + marker, now = Now.UtcDateTime });

        var results = await Run();

        Assert.True(results.Single(r => r.Step == "outbox procesat").Deleted >= 5001);
        Assert.True(results.Single(r => r.Step == "inbox procesat").Deleted >= 1);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType = @type", new { type = "Test.Retention." + marker }));
        Assert.Equal(3, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE @type", new { type = "Test.Retention." + marker + ".%" }));
        Assert.Equal(2, await Query<int>("SELECT COUNT(*) FROM core.InboxProcessed WHERE Consumer = @type", new { type = "Test.Retention." + marker }));
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM core.InboxProcessed AS i JOIN core.Outbox AS o ON o.EventId = i.EventId
            WHERE i.Consumer = @type AND o.Status = 2
            """, new { type = "Test.Retention." + marker }));
    }

    [Fact]
    [Trait("Criteriu", "02.01-4.9")]
    public async Task Idempotency_keys_older_than_the_configured_hours_are_deleted_and_recent_ones_stay()
    {
        await SetPolicy("""{"idempotencyHours":48}""");
        var marker = "ret-" + Guid.NewGuid().ToString("N")[..12];
        await Query<int>("""
            INSERT INTO core.IdempotencyKey (UserId, [Key], RequestType, CreatedAt)
            VALUES (@user, @marker + N'-old', N'Test', DATEADD(hour, -49, @now)),
                   (@user, @marker + N'-recent', N'Test', DATEADD(hour, -30, @now));
            SELECT 1;
            """, new { user = database.Admin, marker, now = Now.UtcDateTime });

        var results = await Run();

        Assert.True(results.Single(r => r.Step == "chei de idempotență").Deleted >= 1);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM core.IdempotencyKey WHERE [Key] = @key", new { key = marker + "-old" }));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.IdempotencyKey WHERE [Key] = @key", new { key = marker + "-recent" }));
    }

    [Fact]
    [Trait("Criteriu", "02.01-4.9")]
    public async Task Login_events_older_than_a_year_are_deleted_and_newer_ones_stay()
    {
        await SetPolicy("""{"loginEventDays":365}""");
        var user = "ret." + Guid.NewGuid().ToString("N")[..10];
        await Query<int>("""
            INSERT INTO core.LoginEvent (OccurredAt, UserName, Success, FailureReason)
            VALUES (DATEADD(day, -366, @now), @user, 1, NULL),
                   (DATEADD(day, -364, @now), @user, 0, 'InvalidPassword');
            SELECT 1;
            """, new { user, now = Now.UtcDateTime });

        var results = await Run();

        Assert.True(results.Single(r => r.Step == "jurnalul autentificărilor").Deleted >= 1);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.LoginEvent WHERE UserName = @user", new { user }));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM core.LoginEvent WHERE UserName = @user AND Success = 1", new { user }));
    }

    [Fact]
    [Trait("Criteriu", "02.01-4.9")]
    public async Task Report_schedule_files_older_than_the_window_are_deleted_the_email_stays_and_a_file_of_an_unsent_email_stays()
    {
        await SetPolicy("""{"reportAttachmentDays":30}""");
        var marker = "ret-" + Guid.NewGuid().ToString("N")[..10];
        // Trei fisiere ale unei programari: vechi si trimis (se sterge), vechi dar cu emailul inca netrimis (ramane), recent (ramane);
        // plus un fisier vechi al altei entitati (nu e atins).
        await Query<int>("""
            DECLARE @files TABLE (Id int, Name nvarchar(255));
            INSERT INTO core.Attachment (CompanyId, EntityType, EntityId, FileName, ContentType, Size, Sha256, StorageKind, Content, CreatedAt, CreatedBy)
            OUTPUT inserted.Id, inserted.FileName INTO @files
            VALUES (@company, 'ReportSchedule', 1, @marker + N'-old.csv', 'text/csv', 1, HASHBYTES('SHA2_256', 0x01), 1, 0x01, DATEADD(day, -31, @now), 1),
                   (@company, 'ReportSchedule', 1, @marker + N'-unsent.csv', 'text/csv', 1, HASHBYTES('SHA2_256', 0x01), 1, 0x01, DATEADD(day, -31, @now), 1),
                   (@company, 'ReportSchedule', 1, @marker + N'-recent.csv', 'text/csv', 1, HASHBYTES('SHA2_256', 0x01), 1, 0x01, DATEADD(day, -29, @now), 1),
                   (@company, 'Invoice', 1, @marker + N'-invoice.pdf', 'application/pdf', 1, HASHBYTES('SHA2_256', 0x01), 1, 0x01, DATEADD(day, -31, @now), 1);
            INSERT INTO core.EmailMessage (CompanyId, ToAddress, Subject, Body, EntityType, EntityId, Status, CreatedBy)
            VALUES (@company, N'ana@exemplu.ro', @marker + N'-sent', N'.', 'ReportSchedule', 1, 2, 1),
                   (@company, N'ana@exemplu.ro', @marker + N'-pending', N'.', 'ReportSchedule', 1, 1, 1);
            INSERT INTO core.EmailMessageAttachment (EmailMessageId, AttachmentId)
            SELECT m.Id, f.Id FROM core.EmailMessage AS m JOIN @files AS f
                ON (m.Subject = @marker + N'-sent' AND f.Name = @marker + N'-old.csv') OR (m.Subject = @marker + N'-pending' AND f.Name = @marker + N'-unsent.csv');
            SELECT 1;
            """, new { company = database.CompanyId, marker, now = Now.UtcDateTime });

        var results = await Run();

        Assert.True(results.Single(r => r.Step == "fișierele rapoartelor programate").Deleted >= 1);
        Assert.Equal(3, await Query<int>("SELECT COUNT(*) FROM core.Attachment WHERE FileName LIKE @marker", new { marker = marker + "-%" }));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM core.Attachment WHERE FileName = @name", new { name = marker + "-old.csv" }));
        Assert.Equal(2, await Query<int>("SELECT COUNT(*) FROM core.EmailMessage WHERE Subject LIKE @marker", new { marker = marker + "-%" }));
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM core.EmailMessageAttachment AS ea JOIN core.EmailMessage AS m ON m.Id = ea.EmailMessageId
            WHERE m.Subject = @subject
            """, new { subject = marker + "-pending" }));
    }
}
