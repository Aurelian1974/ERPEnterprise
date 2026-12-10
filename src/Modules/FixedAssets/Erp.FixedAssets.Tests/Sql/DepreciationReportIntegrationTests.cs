using System.Globalization;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Application.Reports;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Rapoartele M3 (02.15 M3.9): amortizarea lunii fata de luna anterioara, fisele amortizate complet inca in folosinta si fisa de amortizare tiparibila (export).
/// Baza proprie a clasei; starea 4 se scrie direct (amortizarea completa are testul ei in M3.5).
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DepreciationReportIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly DateOnly December = new(2026, 12, 1);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage,
        FixedAssetsPermissions.DepreciationView, FixedAssetsPermissions.DepreciationGenerate, FixedAssetsPermissions.DepreciationValidate]);

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Group(string code) => Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = @Code",
        new { Database.CompanyId, Code = code });

    private static decimal Amount(string text) => decimal.Parse(text, CultureInfo.InvariantCulture);

    private async Task<long> Asset(string name)
    {
        var employee = await Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-RAP')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CLJ-RAP', N'Depozit Cluj', 2, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-RAP';
            """, new { Database.CompanyId });
        var costCenter = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'MF-RAP')
                INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', N'MF-RAP', N'Service', 1);
            SELECT Id FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'MF-RAP';
            """, new { Database.CompanyId });
        var line = new AssetIntakeLineInput(name, await Group("MASUR"), null, 24_000m, 1, LocationId: location, ResponsibleEmployeeId: employee,
            CostCenterId: costCenter);
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), new DateOnly(2026, 11, 10), null, null, "Aport " + name, null, null, false,
            null, [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 28), "Recepție", [new CommissioningMemberInput(employee, true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        return intake.Lines.Single().AssetId;
    }

    [Fact]
    [Trait("Criteriu", "02.15-M3-A4")]
    public async Task The_month_report_compares_with_the_previous_month_and_the_exports_are_produced()
    {
        Allow();
        var assetId = await Asset("Cântar raport");
        var runId = await Send(new GenerateDepreciationRun(December));
        var run = await Send(new GetDepreciationRun(runId));
        Assert.True(Amount(run.BookAmount) > 0m);
        await Send(new ValidateDepreciationRun(runId, run.RowVersion!));

        var report = await Send(new GetDepreciationMonthReport(December));
        var group = Assert.Single(report.Groups);
        Assert.Equal((run.BookAmount, 1, "0.00", 0, run.BookAmount), (group.Current, group.CurrentAssets, group.Previous, group.PreviousAssets, group.Difference));
        Assert.Equal((run.BookAmount, run.BookAmount), (report.Current, report.Difference));
        var january = await Send(new GetDepreciationMonthReport(December.AddMonths(1)));
        Assert.Equal(("0.00", run.BookAmount, 1), (january.Current, january.Previous, january.PreviousAssets));

        // Fisa marcata amortizata complet apare cu amortizarea cumulata si ultima luna; fara dreptul de valori, fara sume.
        Assert.Empty(await Send(new GetFullyDepreciatedAssets()));
        await Execute("UPDATE fa.Asset SET Status = 4 WHERE Id = @Id", new { Id = assetId });
        var done = Assert.Single(await Send(new GetFullyDepreciatedAssets()));
        Assert.Equal(("24000.00", run.BookAmount, December), (done.Gross, done.Depreciation, done.LastDepreciatedMonth));
        Permissions.Remove(FixedAssetsPermissions.AssetViewValues);
        Assert.Null(Assert.Single(await Send(new GetFullyDepreciatedAssets())).Gross);
        Permissions.Add(FixedAssetsPermissions.AssetViewValues);

        foreach (var export in new[]
        {
            new ExportFixedAssetReport(AssetReportCodes.DepreciationMonth, PeriodMonth: December),
            new ExportFixedAssetReport(AssetReportCodes.FullyDepreciated, Format: ReportFormat.Csv),
            new ExportFixedAssetReport(AssetReportCodes.DepreciationSheet, AssetId: assetId, BookCode: AssetBooks.Tax),
        })
        {
            Assert.NotEmpty((await Send(export)).Content);
        }
    }
}
