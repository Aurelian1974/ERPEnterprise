using Erp.Core.Application;
using Erp.Core.Application.Abstractions;
using Erp.Core.Application.Reports;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure;
using Erp.Core.Infrastructure.Licensing;
using MediatR;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Core.Tests.Sql;

/// <summary>Vizualizarile salvate ale motorului de rapoarte (02.01, 3.5; A4.1), pe baza ERP_IT_NOTIF_*: Ana si Bogdan au rolul AUDITOR, Admin are ADMIN.</summary>
[Trait("Category", "Integration")]
public sealed class ReportViewIntegrationTests(NotificationDatabase database) : IClassFixture<NotificationDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeLicense license = new() { ValidUntil = new DateOnly(2099, 12, 31) };

    private async Task<T> Send<T>(int userId, IRequest<T> request)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddErpMediator(typeof(ReportViewIntegrationTests).Assembly);
        services.AddCoreInfrastructure(database.ConnectionString, new LicenseOptions(Development: true));
        services.AddSingleton(database.DataProtection);
        services.AddSingleton<ILicenseInfo>(license);
        var context = new FakeContext { UserId = userId, CompanyId = database.CompanyId };
        context.Permissions.Add(CorePermissions.ReportViewManageOwn);
        services.AddSingleton<ICurrentContext>(context);
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request, Ct);
    }

    private async Task<int> AuditorRoleId()
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new SqlCommand("SELECT Id FROM core.Role WHERE Code = N'AUDITOR'", connection);
        return (int)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static SaveReportView New(string code, string name, int? role = null, bool isDefault = false, string filters = """{"from":"-30d"}""") =>
        new(null, code, name, filters, """["Date","Qty"]""", """[{"col":"Date","dir":"desc"}]""", role, isDefault, null);

    [Fact]
    [Trait("Criteriu", "02.01-3.5")]
    public async Task A_view_is_personal_until_shared_on_a_role_and_only_its_owner_changes_or_deletes_it()
    {
        var auditor = await AuditorRoleId();
        var shared = (await Send(database.Ana, new SaveReportView(null, "inv.StockAtDate", "Echipa", """{"w":1}""", null, null, auditor, false, null))).Id;
        var personal = (await Send(database.Ana, New("inv.StockAtDate", "Doar eu"))).Id;

        var forBogdan = await Send(database.Bogdan, new ListReportViews("inv.StockAtDate"));
        var seen = Assert.Single(forBogdan, v => v.Id == shared);
        Assert.False(seen.IsOwner);
        Assert.DoesNotContain(forBogdan, v => v.Id == personal);
        Assert.DoesNotContain(await Send(database.Admin, new ListReportViews("inv.StockAtDate")), v => v.Id == shared);

        // Un utilizator cu acces la vizualizare o poate doar folosi: nu o modifica si nu o sterge.
        var edit = await Assert.ThrowsAsync<ErpException>(() => Send(database.Bogdan,
            new SaveReportView(shared, "inv.StockAtDate", "Furat", null, null, null, null, false, seen.RowVersion)));
        Assert.Equal("CORE_REPORT_VIEW_NOT_FOUND", edit.Code);
        var delete = await Assert.ThrowsAsync<ErpException>(() => Send(database.Bogdan, new DeleteReportView(shared)));
        Assert.Equal("CORE_REPORT_VIEW_NOT_FOUND", delete.Code);

        Assert.True(await Send(database.Ana, new DeleteReportView(shared)));
        Assert.DoesNotContain(await Send(database.Bogdan, new ListReportViews("inv.StockAtDate")), v => v.Id == shared);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.5")]
    public async Task One_default_per_user_and_report_a_duplicate_name_is_refused_and_a_stale_version_is_a_conflict()
    {
        var first = (await Send(database.Ana, New("purch.Spend", "Prima", isDefault: true))).Id;
        var saved = await Send(database.Ana, New("purch.Spend", "A doua", isDefault: true));
        var second = saved.Id;
        var list = await Send(database.Ana, new ListReportViews("purch.Spend"));
        // Fosta implicita isi schimba si ea versiunea: salvarea o intoarce, ca modificarea ei urmatoare sa nu fie refuzata fara recitire.
        Assert.Equal((first, list.Single(v => v.Id == first).RowVersion), (saved.FormerDefault?.Id, Convert.ToBase64String(saved.FormerDefault!.RowVersion)));
        Assert.Equal(second, list[0].Id);
        Assert.True(list[0].IsDefault);
        Assert.False(list.Single(v => v.Id == first).IsDefault);

        // Alt raport are propria implicita; numele se repeta voie intre rapoarte, nu in acelasi raport.
        await Send(database.Ana, New("purch.Other", "Prima", isDefault: true));
        var duplicate = await Assert.ThrowsAsync<ErpException>(() => Send(database.Ana, New("purch.Spend", "Prima")));
        Assert.Equal("CORE_REPORT_VIEW_DUPLICATE", duplicate.Code);

        var current = list.Single(v => v.Id == first);
        saved = await Send(database.Ana, new SaveReportView(first, "purch.Spend", "Prima (nou)", current.FiltersJson, null, null, null, false, current.RowVersion));
        Assert.Null(saved.FormerDefault);
        var stale = await Assert.ThrowsAsync<ErpException>(() => Send(database.Ana,
            new SaveReportView(first, "purch.Spend", "Prima (alt nume)", null, null, null, null, false, current.RowVersion)));
        Assert.Equal("CORE_REPORT_VIEW_STALE", stale.Code);
        // Versiunea intoarsa de salvare ajunge pentru modificarea urmatoare, fara recitirea listei.
        await Send(database.Ana, new SaveReportView(first, "purch.Spend", "Prima (din nou)", null, null, null, null, false, Convert.ToBase64String(saved.RowVersion)));
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.5")]
    public async Task The_json_must_be_valid_and_the_report_code_has_the_module_dot_report_form()
    {
        await Assert.ThrowsAsync<ErpValidationException>(() => Send(database.Ana, New("raport", "Fara modul")));
        var bad = await Assert.ThrowsAsync<ErpException>(() => Send(database.Ana, New("inv.Json", "Rupt", filters: "{nu e json")));
        Assert.Equal("CORE_INVALID_REFERENCE", bad.Code);
    }
}
