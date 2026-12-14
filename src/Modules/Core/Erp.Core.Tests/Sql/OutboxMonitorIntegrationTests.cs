using Dapper;
using Erp.Core.Application;
using Erp.Core.Application.Integration;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure;
using Erp.Core.Infrastructure.Licensing;
using MediatR;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Core.Tests.Sql;

/// <summary>
/// Monitorul de integrari (02.01, 4.5 si 11.1; PLAN-NUCLEU N3.1): contoarele, lista cu filtre, detaliul cu consumatorii care au procesat mesajul
/// si reluarea celor esuate, cu audit; vizibilitatea pe firmele pe care utilizatorul are Core.Integration.Monitor.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class OutboxMonitorIntegrationTests(NotificationDatabase database) : IClassFixture<NotificationDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<T> Send<T>(int userId, IRequest<T> request, bool withPermission = true)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddErpMediator(typeof(OutboxMonitorIntegrationTests).Assembly);
        services.AddCoreInfrastructure(database.ConnectionString, new LicenseOptions(Development: true));
        services.AddSingleton(database.DataProtection);
        services.AddSingleton<ILicenseInfo>(new FakeLicense { ValidUntil = new DateOnly(2099, 12, 31) });
        services.AddSingleton(TimeProvider.System);
        var context = new FakeContext { UserId = userId, CompanyId = database.CompanyId };
        if (withPermission)
        {
            context.Permissions.Add(CorePermissions.IntegrationMonitor);
        }

        services.AddSingleton<ICurrentContext>(context);
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request, Ct);
    }

    private async Task<T> Query<T>(string sql, object? parameters = null)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        return await connection.QuerySingleAsync<T>(sql, parameters);
    }

    /// <summary>Patru mesaje cu tipul dat: in asteptare, esuat, procesat (cu un consumator in inbox) pe firma, plus unul esuat fara firma.</summary>
    private Task<int> Seed(string type, string marker) => Query<int>("""
        INSERT INTO core.Outbox (EventId, EventType, EventVersion, CompanyId, CorrelationId, Payload, OccurredAt, Status, Attempts, ProcessedAt, LastError, CreatedAt)
        VALUES (NEWID(), @type, 1, @company, NEWID(), N'{"number":"P-' + @marker + N'"}', SYSUTCDATETIME(), 0, 1, NULL, N'timeout', DATEADD(minute, -3, SYSUTCDATETIME())),
               (NEWID(), @type, 1, @company, NEWID(), N'{"number":"F-' + @marker + N'"}', SYSUTCDATETIME(), 2, 5, NULL, N'certificat expirat', SYSUTCDATETIME()),
               (NEWID(), @type, 1, @company, NEWID(), N'{"number":"D-' + @marker + N'"}', SYSUTCDATETIME(), 1, 1, SYSUTCDATETIME(), NULL, DATEADD(second, -2, SYSUTCDATETIME())),
               (NEWID(), @type, 1, NULL, NEWID(), N'{"number":"N-' + @marker + N'"}', SYSUTCDATETIME(), 2, 5, NULL, N'smtp', SYSUTCDATETIME());
        INSERT INTO core.InboxProcessed (EventId, Consumer)
        SELECT EventId, N'Erp.Finance.Test.Consumer' FROM core.Outbox WHERE EventType = @type AND Status = 2 AND CompanyId IS NOT NULL;
        SELECT 1;
        """, new { type, marker, company = database.CompanyId });

    [Fact]
    [Trait("Criteriu", "02.01-4.5")]
    public async Task The_monitor_counts_filters_and_details_messages_and_a_retry_puts_failed_ones_back_in_the_queue_with_audit()
    {
        var marker = Guid.NewGuid().ToString("N")[..10];
        var type = "Test.Monitor." + marker;
        await Seed(type, marker);

        var summary = await Send(database.Admin, new GetOutboxSummary());
        Assert.True(summary.Pending >= 1);
        Assert.True(summary.Failed >= 2);
        Assert.True(summary.ProcessedLast24h >= 1);
        Assert.NotNull(summary.OldestPendingAt);
        Assert.NotNull(summary.AverageProcessingMs);

        // Filtrele: starea si tipul; tipul apare in lista filtrului; cautarea in continut gaseste numarul documentului.
        var failed = await Send(database.Admin, new SearchOutbox(Status: OutboxStatus.Failed, EventType: type));
        Assert.Equal(2, failed.Total);
        Assert.Contains(type, failed.EventTypes);
        Assert.Contains(failed.Items, i => i.CompanyName == null && i.LastError == "smtp");
        var processed = Assert.Single((await Send(database.Admin, new SearchOutbox(Search: "D-" + marker))).Items);
        Assert.Equal(OutboxStatus.Processed, processed.Status);
        Assert.True(processed.DurationMs >= 1000);

        // Detaliul arata continutul, eroarea si consumatorul care l-a procesat deja.
        var item = failed.Items.Single(i => i.CompanyName != null);
        var detail = await Send(database.Admin, new GetOutboxMessage(item.Id));
        Assert.Equal("certificat expirat", detail.LastError);
        Assert.Contains("F-" + marker, detail.Payload, StringComparison.Ordinal);
        Assert.Equal("Erp.Finance.Test.Consumer", Assert.Single(detail.Consumers).Consumer);

        // Reluarea unui mesaj: in asteptare, incercarile de la zero, livrare imediata, cu audit; a doua oara nu mai e esuat (50090).
        Assert.Equal(1, (await Send(database.Admin, new RetryOutboxMessages([item.Id]))).Retried);
        Assert.Equal((0, 0), await Query<(int, int)>("SELECT CAST(Status AS int), Attempts FROM core.Outbox WHERE Id = @Id AND NextAttemptAt IS NULL", new { item.Id }));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.AuditEntry WHERE Action = N'Core.Outbox.Retry' AND EntityType = N'Core.Outbox' AND EntityId = @Id",
            new { item.Id }));
        var again = await Assert.ThrowsAsync<ErpException>(() => Send(database.Admin, new RetryOutboxMessages([item.Id])));
        Assert.Equal("CORE_OUTBOX_NOT_FAILED", again.Code);
        Assert.Equal(ErpErrorKind.Conflict, again.Kind);

        // „Reîncearcă toate eșuatele”: si cel fara firma (Administratorul are dreptul pe toate firmele).
        Assert.True((await Send(database.Admin, new RetryOutboxMessages(null))).Retried >= 1);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType = @type AND Status = 2", new { type }));
    }

    [Fact]
    [Trait("Criteriu", "02.01-4.5")]
    public async Task A_user_without_the_monitor_right_on_any_company_sees_nothing_and_without_the_permission_is_refused()
    {
        var marker = Guid.NewGuid().ToString("N")[..10];
        var type = "Test.Hidden." + marker;
        await Seed(type, marker);
        var id = await Query<long>("SELECT TOP (1) Id FROM core.Outbox WHERE EventType = @type AND Status = 2 ORDER BY Id", new { type });

        // Ana are rolul AUDITOR pe firma, fara Core.Integration.Monitor in baza: lista goala, detaliul 404, reluarea 50090.
        Assert.Equal(0, (await Send(database.Ana, new SearchOutbox(EventType: type))).Total);
        Assert.Equal(0, (await Send(database.Ana, new GetOutboxSummary())).Failed);
        Assert.Equal(ErpErrorKind.NotFound, (await Assert.ThrowsAsync<ErpException>(() => Send(database.Ana, new GetOutboxMessage(id)))).Kind);
        Assert.Equal("CORE_OUTBOX_NOT_FAILED", (await Assert.ThrowsAsync<ErpException>(() => Send(database.Ana, new RetryOutboxMessages([id])))).Code);
        Assert.Equal(2, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType = @type AND Status = 2", new { type }));

        var forbidden = await Assert.ThrowsAsync<ErpException>(() => Send(database.Admin, new GetOutboxSummary(), withPermission: false));
        Assert.Equal(ErpErrorKind.Forbidden, forbidden.Kind);
    }
}
