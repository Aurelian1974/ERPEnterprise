using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Reporting;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Disposals;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Situatia activelor imobilizate pentru F40 (02.15 M7 6; pasul M7.5; M7-A6): pe fiecare cont, sold initial + cresteri - reduceri = sold final (brut,
/// amortizare, ajustari), soldul final egal cu jurnalul contabil, casarea validata in „din care casari”, iar F40 (coloana 4, functia DC) o arata.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class StatementIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly DateOnly From = new(2026, 1, 1);

    private static readonly DateOnly To = new(2026, 12, 31);

    protected override System.Reflection.Assembly[] ModuleAssemblies => [FinanceApplication.Assembly];

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    private async Task<long> Asset(string name, decimal value, int? costCenter = null)
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'AUTO'", new { Database.CompanyId });
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-F40')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CJ-F40', N'Depozit F40', 1, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-F40';
            """, new { Database.CompanyId });
        var line = new AssetIntakeLineInput(name, group, null, value, 1, LocationId: location, ResponsibleEmployeeId: await Admin(), CostCenterId: costCenter);
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), new DateOnly(2026, 11, 10), null, null, "Aport", null, null, false, null,
            [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 20), "Recepție", [new CommissioningMemberInput(await Admin(), true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        return intake.Lines.Single().AssetId;
    }

    private async Task Scrap(long assetId)
    {
        var saved = await Send(new CreateAssetDisposal(await Transaction("IMF-CAS"), new DateOnly(2026, 12, 15), null, null, "Casare F40",
            [new AssetDisposalLineInput(assetId)], [new DisposalMemberInput(await Admin(), true, "Președinte")]));
        var document = await Send(new GetAssetDisposal(saved.Id));
        await Send(new ApproveAssetDisposal(document.Id, true, document.RowVersion));
        document = await Send(new GetAssetDisposal(document.Id));
        await Send(new ValidateAssetDisposal(document.Id, document.RowVersion));
    }

    private async Task<IReadOnlyList<FixedAssetStatementRowDto>> Statement()
    {
        await using var provider = Services(null, null);
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IFixedAssetStatementQuery>().GetAsync(Database.CompanyId, From, To, Ct);
    }

    private async Task<decimal> F40(string rowCode)
    {
        var id = await Query<int>("SELECT TOP (1) Id FROM fin.ReportDefinition WHERE Code = 'F40' AND CompanyId IS NULL ORDER BY Id DESC", null);
        var result = await Send(new RunReport(id, From, To));
        var current = result.Rows.Single(r => r.RowCode == rowCode).Current;
        return current is null ? 0m : decimal.Parse(current, CultureInfo.InvariantCulture);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M7-A6")]
    public async Task Each_account_rolls_forward_and_the_scrap_reaches_the_f40_column_4()
    {
        Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate, FixedAssetsPermissions.AssetView,
            FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage, FixedAssetsPermissions.DisposalCreate,
            FixedAssetsPermissions.DisposalValidate, FixedAssetsPermissions.DisposalApprove, FinancePermissions.ReportTrialBalance]);
        var account = await Query<string>("SELECT AssetAccountCode FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'AUTO'", new { Database.CompanyId });
        var before = (await Statement()).Where(r => r.AccountCode == account).Sum(r => r.GrossScrapped);
        var f40Before = await F40("F40.21.4");

        var truck = await Asset("Autoutilitară (casare F40)", 48_500m);
        await Scrap(truck);

        var rows = await Statement();
        Assert.NotEmpty(rows);
        foreach (var r in rows)
        {
            Assert.Equal(r.GrossClosing, r.GrossOpening + r.GrossIncreases - r.GrossDecreases);
            Assert.Equal(r.DepreciationClosing, r.DepreciationOpening + r.DepreciationYear - r.DepreciationDecreases);
            Assert.Equal(r.ImpairmentClosing, r.ImpairmentOpening + r.ImpairmentIncreases - r.ImpairmentDecreases);
            Assert.InRange(r.GrossScrapped, 0m, r.GrossDecreases);
        }

        // Soldul final pe toate conturile = jurnalul contabil al mijloacelor fixe (fara obiectele de inventar).
        Assert.Equal(await Query<decimal>("""
            SELECT ISNULL(SUM(l.GrossDelta), 0) FROM fa.AssetLedger AS l JOIN fa.Asset AS a ON a.Id = l.AssetId JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
            WHERE a.CompanyId = @CompanyId AND l.BookCode = 'BOOK' AND g.Nature <> 5
            """, new { Database.CompanyId }), rows.Sum(r => r.GrossClosing));

        Assert.Equal(before + 48_500m, rows.Where(r => r.AccountCode == account).Sum(r => r.GrossScrapped));
        Assert.Equal(f40Before + 48_500m, await F40("F40.21.4"));

        // Coloanele F40 filtrate pe centrul de cost: casarile pe centrul liniei de casare (plan 5.1); fisa fara centru ramane pe null.
        var costCenter = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-F40')
                INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', N'CC-F40', N'Atelier F40', 1);
            SELECT Id FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-F40';
            """, new { Database.CompanyId });
        await Scrap(await Asset("Autoutilitară (casare F40, atelier)", 30_000m, costCenter));
        IReadOnlyList<FixedAssetScrapDto> byCostCenter = [];
        await using (var provider = Services(null, null))
        await using (var scope = provider.CreateAsyncScope())
        {
            byCostCenter = await scope.ServiceProvider.GetRequiredService<IFixedAssetStatementQuery>().GetScrapByCostCenterAsync(Database.CompanyId, From, To, Ct);
        }

        Assert.Equal(30_000m, byCostCenter.Single(r => r.AccountCode == account && r.CostCenterId == costCenter).GrossScrapped);
        Assert.Equal((await Statement()).Where(r => r.AccountCode == account).Sum(r => r.GrossScrapped),
            byCostCenter.Where(r => r.AccountCode == account).Sum(r => r.GrossScrapped));

        // Vederea publicata are miscarile fisei (intrarea si casarea).
        Assert.Equal(0m, await Query<decimal>("SELECT SUM(GrossDelta) FROM fa.vw_AssetLedgerFact WHERE AssetId = @Id AND BookCode = 'BOOK'", new { Id = truck }));
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM fa.vw_AssetLedgerFact WHERE AssetId = @Id AND BookCode = 'BOOK' AND MovementType = 'DISPOSAL'
            """, new { Id = truck }));
    }
}
