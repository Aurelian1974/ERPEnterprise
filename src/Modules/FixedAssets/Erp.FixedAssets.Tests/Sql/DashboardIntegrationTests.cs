using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Application.Reports;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Tabloul de bord al mijloacelor fixe (02.15 M7 3.5; pasul M7.7a; m7-07): fisele receptionate (cu sau fara PIF) cresc numarul, valoarea bruta si neta si
/// grupa lui; amortizarea are 7 luni (ultima = luna datei, estimata fara AML validat); fisa receptionata fara PIF de peste 30 de zile intra in
/// „De facut”; imobilizarile de preluat se numara numai cu dreptul de preluare.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DashboardIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly DateOnly AsOf = new(2026, 12, 15);

    // Sumele vin ca text invariant (plan 5.1, E19a).
    private static decimal D(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    private async Task<AssetIntakeDto> Intake(string name, decimal value, DateOnly date)
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'AUTO'", new { Database.CompanyId });
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-DASH')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CJ-DASH', N'Parc auto Cluj', 1, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-DASH';
            """, new { Database.CompanyId });
        var line = new AssetIntakeLineInput(name, group, null, value, 1, LocationId: location, ResponsibleEmployeeId: await Admin());
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), date, null, null, "Aport", null, null, false, null, [line], null));
        return await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M7-A1")]
    public async Task The_dashboard_counts_a_new_asset_its_group_seven_months_and_the_todo_list()
    {
        Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate, FixedAssetsPermissions.AssetView,
            FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage]);
        var before = await Send(new GetFixedAssetDashboard(AsOf));

        var intake = await Intake("Autoutilitară Ford Transit", 120_000m, new DateOnly(2026, 11, 10));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 20), "Recepție", [new CommissioningMemberInput(await Admin(), true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        await Intake("Stivuitor fără PIF", 45_000m, new DateOnly(2026, 10, 1));

        var after = await Send(new GetFixedAssetDashboard(AsOf));
        Assert.Equal(AsOf, after.AsOf);
        // Fisa receptionata fara PIF e deja in evidenta (receptia inregistreaza valoarea in contul imobilizarii): ambele se numara.
        Assert.Equal(before.Kpis.AssetCount + 2, after.Kpis.AssetCount);
        Assert.Equal(D(before.Kpis.Gross) + 165_000m, D(after.Kpis.Gross));
        Assert.Equal(D(before.Kpis.Net) + 165_000m, D(after.Kpis.Net));
        Assert.Matches(@"^-?\d+\.\d{2}$", after.Kpis.Gross);
        var auto = after.Groups.Single(g => g.GroupCode == "AUTO");
        Assert.Equal(D(before.Groups.SingleOrDefault(g => g.GroupCode == "AUTO")?.Gross ?? "0") + 165_000m, D(auto.Gross));
        Assert.Equal(D(after.Kpis.Gross), after.Groups.Sum(g => D(g.Gross)));

        Assert.Equal(7, after.Months.Count);
        Assert.Equal(new DateOnly(2026, 6, 1), after.Months[0].PeriodMonth);
        Assert.Equal(new DateOnly(2026, 12, 1), after.Months[^1].PeriodMonth);
        Assert.True(after.Months[^1].IsEstimate);
        Assert.True(D(after.Months[^1].Planned) > D(before.Months[^1].Planned));

        Assert.Equal(before.Todo.AwaitingCommissioning + 1, after.Todo.AwaitingCommissioning);
        Assert.NotNull(after.Todo.PendingIntakes);

        // Fara dreptul de preluare, coada din receptii nu se numara.
        Permissions.Remove(FixedAssetsPermissions.IntakeCreate);
        Assert.Null((await Send(new GetFixedAssetDashboard(AsOf))).Todo.PendingIntakes);
        Permissions.Remove(FixedAssetsPermissions.AssetViewValues);
        await Assert.ThrowsAnyAsync<ErpException>(() => Send(new GetFixedAssetDashboard(AsOf)));
    }
}
