using Dapper;
using Erp.Core.Application;
using Erp.Core.Application.Abstractions;
using Erp.Core.Application.Reports;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure;
using Erp.Core.Infrastructure.Licensing;
using Erp.Core.Infrastructure.Messaging;
using Erp.Core.Infrastructure.Reports;
using MediatR;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Core.Tests.Sql;

/// <summary>
/// Trimiterea programata a rapoartelor (02.01, 3.5; A4.3), pe baza ERP_IT_NOTIF_*: Ana (AUDITOR, fara dreptul Core.Item.Manage), Admin (ADMIN, toate drepturile),
/// Bogdan (fara email). Raportul de test cere Core.Item.Manage: ruleaza doar pentru cine il are.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ReportScheduleIntegrationTests(NotificationDatabase database) : IClassFixture<NotificationDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateTimeOffset Now = new(2026, 12, 6, 7, 0, 0, TimeSpan.Zero);

    private readonly FakeLicense license = new() { ValidUntil = new DateOnly(2099, 12, 31) };

    private readonly List<string> logged = [];

    private ServiceCollection Base()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider>(new CapturingLogger(logged));
        services.AddErpMediator(typeof(ReportScheduleIntegrationTests).Assembly);
        services.AddCoreInfrastructure(database.ConnectionString, new LicenseOptions(Development: true));
        services.AddSingleton(database.DataProtection);
        services.AddSingleton<ILicenseInfo>(license);
        services.AddSingleton<TimeProvider>(new FixedTime(Now));
        return services;
    }

    private async Task<T> Send<T>(int userId, IRequest<T> request)
    {
        var services = Base();
        var context = new FakeContext { UserId = userId, CompanyId = database.CompanyId };
        context.Permissions.Add(CorePermissions.ReportViewManageOwn);
        context.Permissions.Add(CorePermissions.ReportScheduleManage);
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

    /// <summary>Firma din fixture e inserata direct, fara versiune; la salvarea obisnuita a firmei versiunea exista mereu (antetul PDF/emailului o citeste).</summary>
    private async Task EnsureCompanyVersion() => await Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.CompanyVersion WHERE CompanyId = @company)
            INSERT INTO core.CompanyVersion (CompanyId, ValidFrom, Name, VatPayer, VatOnCollection, TradeRegisterNo, Address, City, CountryCode, ModifiedAt, ModifiedBy)
            SELECT Id, '2026-01-01', Name, VatPayer, VatOnCollection, TradeRegisterNo, Address, City, CountryCode, SYSUTCDATETIME(), 1 FROM core.Company WHERE Id = @company;
        SELECT 1;
        """, new { company = database.CompanyId });

    private async Task<int> NewView(string name, string filters = "{}") =>
        await Send(database.Ana, new SaveReportView(null, "test.Report", name, filters, null, null, null, false, null));

    private static SaveReportSchedule Schedule(int view, IReadOnlyList<int> recipients, bool onlyIfRows = false, bool active = true, ReportFormat format = ReportFormat.Csv) =>
        new(null, view, ReportFrequencies.Daily, "09:00", null, null, format, onlyIfRows, active, recipients, null);

    [Fact]
    [Trait("Criteriu", "02.01-3.5")]
    public async Task A_schedule_is_owned_toggled_and_removed_with_its_view_and_recipients_must_be_active_users_with_email()
    {
        var view = await NewView("Programat CRUD");
        var id = await Send(database.Ana, Schedule(view, [database.Admin]));
        var saved = Assert.Single(await Send(database.Ana, new ListReportSchedules(view)));
        Assert.True(saved.IsActive);
        Assert.Equal(new DateTime(2026, 12, 7, 7, 0, 0, DateTimeKind.Utc), saved.NextRunAt);
        Assert.Equal("09:00", saved.RunTime);
        Assert.Equal([database.Admin], saved.Recipients.Select(r => r.UserId));

        // Bifa de activare: oprita nu mai are scadenta, pastreaza setarile; reactivata, porneste de la urmatoarea ora.
        Assert.True(await Send(database.Ana, new SetReportScheduleActive(id, false)));
        var off = Assert.Single(await Send(database.Ana, new ListReportSchedules(view)));
        Assert.False(off.IsActive);
        Assert.Equal("09:00", off.RunTime);
        Assert.True(await Send(database.Ana, new SetReportScheduleActive(id, true)));
        Assert.True(Assert.Single(await Send(database.Ana, new ListReportSchedules(view))).IsActive);

        // Alt utilizator nu o vede, nu o modifica si nu o sterge.
        Assert.Empty(await Send(database.Admin, new ListReportSchedules(view)));
        var foreign = await Assert.ThrowsAsync<ErpException>(() => Send(database.Admin, new SetReportScheduleActive(id, false)));
        Assert.Equal("CORE_REPORT_SCHEDULE_NOT_FOUND", foreign.Code);

        // Destinatari: fara email (Bogdan), dezactivat (Inactive) sau lista goala sunt refuzati.
        var noEmail = await Assert.ThrowsAsync<ErpException>(() => Send(database.Ana, Schedule(view, [database.Bogdan])));
        Assert.Equal("CORE_REPORT_SCHEDULE_RECIPIENT_INVALID", noEmail.Code);
        var inactive = await Assert.ThrowsAsync<ErpException>(() => Send(database.Ana, Schedule(view, [database.Inactive])));
        Assert.Equal("CORE_REPORT_SCHEDULE_RECIPIENT_INVALID", inactive.Code);
        await Assert.ThrowsAsync<ErpValidationException>(() => Send(database.Ana, Schedule(view, [])));

        // Versiune depasita: a doua salvare cu aceeasi versiune e conflict.
        var current = Assert.Single(await Send(database.Ana, new ListReportSchedules(view)));
        var update = new SaveReportSchedule(id, view, ReportFrequencies.Weekly, "08:30", 1, null, ReportFormat.Pdf, true, true, [database.Admin], current.RowVersion);
        await Send(database.Ana, update);
        var stale = await Assert.ThrowsAsync<ErpException>(() => Send(database.Ana, update));
        Assert.Equal("CORE_REPORT_SCHEDULE_STALE", stale.Code);

        // Stergerea vizualizarii o ia si pe ea.
        Assert.True(await Send(database.Ana, new DeleteReportView(view)));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM core.ReportSchedule WHERE Id = @id", new { id }));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM core.ReportScheduleRecipient WHERE ScheduleId = @id", new { id }));
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.5")]
    public async Task The_runner_runs_the_report_with_each_recipients_rights_sends_one_email_with_the_file_and_never_twice()
    {
        await EnsureCompanyVersion();
        var view = await NewView("Programat rulare");
        var id = await Send(database.Ana, Schedule(view, [database.Ana, database.Admin]));
        var off = await Send(database.Ana, new SaveReportView(null, "test.Report", "Oprit", "{}", null, null, null, false, null));
        var inactiveId = await Send(database.Ana, Schedule(off, [database.Admin], active: false));
        await Query<int>("UPDATE core.ReportSchedule SET NextRunAt = DATEADD(HOUR, -1, @now) WHERE Id IN (@id, @inactiveId); SELECT 1;",
            new { now = Now.UtcDateTime, id, inactiveId });

        var services = Base();
        services.AddOutboxDispatcher(database.ConnectionString);
        services.AddScoped<IReportSource, TestReportSource>();
        services.AddTransient<ReportScheduleRunner>();
        await using var provider = services.BuildServiceProvider();

        var sent = await provider.GetRequiredService<ReportScheduleRunner>().RunDueAsync(Ct);
        Assert.True(sent == 1, string.Join(" | ", logged) + " :: " + (await Send(database.Ana, new ListReportSchedules(view)))[0].LastMessage);

        // Ana nu are Core.Item.Manage: nu primeste nimic. Admin primeste CSV-ul atasat.
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM core.EmailMessage WHERE EntityType = 'ReportSchedule' AND EntityId = @id AND ToAddress = N'ana@exemplu.ro'", new { id }));
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM core.EmailMessage AS m JOIN core.EmailMessageAttachment AS a ON a.EmailMessageId = m.Id
            JOIN core.Attachment AS f ON f.Id = a.AttachmentId
            WHERE m.EntityType = 'ReportSchedule' AND m.EntityId = @id AND m.ToAddress = N'admin@exemplu.ro' AND f.FileName LIKE N'test.Report-20261206%.csv'
            """, new { id }));
        var after = Assert.Single(await Send(database.Ana, new ListReportSchedules(view)));
        Assert.Equal(ReportRunStatuses.Partial, after.LastStatus);
        Assert.True(after.NextRunAt > Now.UtcDateTime);
        Assert.Contains("1 fără drept", after.LastMessage, StringComparison.Ordinal);

        // A doua trecere nu mai trimite nimic (programarea a fost mutata inainte de trimitere); cea dezactivata nu a rulat.
        Assert.Equal(0, await provider.GetRequiredService<ReportScheduleRunner>().RunDueAsync(Ct));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM core.EmailMessage WHERE EntityType = 'ReportSchedule' AND EntityId = @inactiveId", new { inactiveId }));
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.5")]
    public async Task A_report_without_rows_is_skipped_when_asked_and_the_status_says_so()
    {
        await EnsureCompanyVersion();
        var view = await NewView("Programat gol", """{"empty":true}""");
        var id = await Send(database.Ana, Schedule(view, [database.Admin], onlyIfRows: true));
        await Query<int>("UPDATE core.ReportSchedule SET NextRunAt = DATEADD(HOUR, -1, @now) WHERE Id = @id; SELECT 1;", new { now = Now.UtcDateTime, id });

        var services = Base();
        services.AddOutboxDispatcher(database.ConnectionString);
        services.AddScoped<IReportSource, TestReportSource>();
        services.AddTransient<ReportScheduleRunner>();
        await using var provider = services.BuildServiceProvider();
        Assert.Equal(0, await provider.GetRequiredService<ReportScheduleRunner>().RunDueAsync(Ct));

        var schedule = Assert.Single(await Send(database.Ana, new ListReportSchedules(view)));
        Assert.Equal(ReportRunStatuses.Skipped, schedule.LastStatus);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM core.EmailMessage WHERE EntityType = 'ReportSchedule' AND EntityId = @id", new { id }));
    }

    private sealed class CapturingLogger(List<string> sink) : Microsoft.Extensions.Logging.ILoggerProvider, Microsoft.Extensions.Logging.ILogger
    {
        public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => logLevel >= Microsoft.Extensions.Logging.LogLevel.Warning;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => sink.Add($"{formatter(state, exception)} {exception?.Message}");

        public void Dispose()
        {
        }
    }

    /// <summary>Raport de test: cere Core.Item.Manage din contextul in care ruleaza; cu {"empty":true} nu are randuri.</summary>
    private sealed class TestReportSource(ICurrentContext context) : IReportSource
    {
        public string ReportCode => "test.Report";

        public Task<ReportTable> RunAsync(string? filtersJson, DateOnly today, CancellationToken ct)
        {
            if (!context.HasPermission(CorePermissions.ItemManage))
            {
                throw new ErpException(ErpErrorKind.Forbidden, CoreErrorCodes.Forbidden, "Raportul cere Core.Item.Manage.");
            }

            IReadOnlyList<IReadOnlyList<string?>> rows = filtersJson?.Contains("empty", StringComparison.Ordinal) == true ? [] : [["Alfa", "10"]];
            return Task.FromResult(new ReportTable("Raport de test", "Test", [new ReportColumn("n", "Nume"), new ReportColumn("v", "Valoare", true)], rows));
        }
    }
}
