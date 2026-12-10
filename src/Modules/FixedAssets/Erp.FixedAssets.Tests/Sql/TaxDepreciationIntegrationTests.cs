using System.Globalization;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Application.Reports;
using Erp.FixedAssets.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Contabil vs fiscal (02.15 M3.7, ecranul m3-03): luna validata pe o fisa din grupa cu plafon lunar (scris direct, ca plafonul autoturismelor M1) da
/// partea deductibila plafonata pe luna de referinta, aceleasi sume prin IFiscalDepreciationQuery (D100/D101) si exportul. Baza proprie a clasei.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class TaxDepreciationIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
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
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-FIS')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CLJ-FIS', N'Depozit Cluj', 2, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-FIS';
            """, new { Database.CompanyId });
        var costCenter = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'MF-FIS')
                INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', N'MF-FIS', N'Service', 1);
            SELECT Id FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'MF-FIS';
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
    public async Task The_cap_limits_the_deductible_tax_depreciation_of_each_reference_month()
    {
        Allow();
        await Asset("Autoturism fiscal");
        await Execute("UPDATE fa.AssetGroup SET FiscalDepreciationCap = 100 WHERE CompanyId = @CompanyId AND Code = N'MASUR'", new { Database.CompanyId });
        var runId = await Send(new GenerateDepreciationRun(December));
        var run = await Send(new GetDepreciationRun(runId));
        await Send(new ValidateDepreciationRun(runId, run.RowVersion!));
        var tax = Amount(run.TaxAmount);
        Assert.True(tax > 100m, run.TaxAmount);

        var report = await Send(new GetTaxDepreciationDifferences(2026));
        Assert.Equal((run.BookAmount, run.TaxAmount, "100.00"), (report.Total.Book, report.Total.Tax, report.Total.Deductible));
        Assert.Equal(tax - 100m, Amount(report.Total.NonDeductible));
        Assert.Equal((run.BookAmount, "100.00"), (report.D101Row28, report.D101Row11));
        var group = Assert.Single(report.Groups);
        Assert.Equal(("MASUR", 1), (group.Code, group.Assets));
        var limited = Assert.Single(report.LimitedAssets);
        Assert.Equal(("100.00", 1, 1), (limited.MonthlyCap, limited.Months, limited.CappedMonths));

        FiscalDepreciationSummaryDto? year = null, november = null;
        await InTransaction(async sp =>
        {
            var query = sp.GetRequiredService<IFiscalDepreciationQuery>();
            year = await query.GetSummaryAsync(Database.CompanyId, 2026, 12, Ct);
            november = await query.GetSummaryAsync(Database.CompanyId, 2026, 11, Ct);
        });
        Assert.Equal((Amount(run.BookAmount), tax, 100m, tax - 100m), (year!.BookDepreciation, year.TaxDepreciation, year.TaxDeductible, year.TaxNonDeductible));
        Assert.Equal((0m, 0m), (november!.BookDepreciation, november.TaxDeductible));

        Assert.NotEmpty((await Send(new ExportFixedAssetReport(AssetReportCodes.TaxDifferences, Year: 2026))).Content);
    }
}
