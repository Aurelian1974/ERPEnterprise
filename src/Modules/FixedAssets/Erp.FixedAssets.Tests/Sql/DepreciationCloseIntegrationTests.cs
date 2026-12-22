using Erp.Core.Contracts;
using Erp.Finance.Contracts.Periods;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Amortizarea si inchiderea lunii (02.15 M3.6): pasul C3 DEPRECIATION neindeplinit cat AML-ul e ciorna, indeplinit dupa validare, din nou neindeplinit
/// cand o fisa eligibila ramane in afara documentului; jobul lunar genereaza ciorna o singura data. Baza proprie a clasei.
/// </summary>
[Trait("Category", "Integration")]
public sealed class DepreciationCloseIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly DateOnly December = new(2026, 12, 1);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage,
        FixedAssetsPermissions.DepreciationView, FixedAssetsPermissions.DepreciationGenerate, FixedAssetsPermissions.DepreciationValidate]);

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Employee() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    private async Task<long> Asset(string name)
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'MASUR'", new { Database.CompanyId });
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-DEP')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CLJ-DEP', N'Depozit Cluj', 2, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-DEP';
            """, new { Database.CompanyId });
        var costCenter = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'MF-C3')
                INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', N'MF-C3', N'Service', 1);
            SELECT Id FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'MF-C3';
            """, new { Database.CompanyId });
        var line = new AssetIntakeLineInput(name, group, null, 24_000m, 1, LocationId: location, ResponsibleEmployeeId: await Employee(), CostCenterId: costCenter);
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), new DateOnly(2026, 11, 10), null, null, "Aport " + name, null, null, false,
            null, [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 28), "Recepție", [new CommissioningMemberInput(await Employee(), true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        return intake.Lines.Single().AssetId;
    }

    private async Task<CloseCheckResult> Check(DateOnly month)
    {
        CloseCheckResult? result = null;
        await InTransaction(async sp => result = await sp.GetServices<IPeriodCloseCheck>().Single(c => c.Code == "DEPRECIATION")
            .RunAsync(Database.CompanyId, month, month.AddMonths(1).AddDays(-1), Ct));
        return result!;
    }

    private async Task<DepreciationMonthStatusDto> Status(DateOnly month)
    {
        DepreciationMonthStatusDto? result = null;
        await InTransaction(async sp => result = await sp.GetRequiredService<IDepreciationStatusQuery>().GetMonthStatusAsync(Database.CompanyId, month, Ct));
        return result!;
    }

    [Fact]
    [Trait("Criteriu", "02.15-M3-A8")]
    public async Task The_close_step_is_met_only_after_validation_and_with_every_eligible_asset_included()
    {
        Allow();
        // Clasa are o singura baza: fisele celuilalt test (in orice ordine ar rula) sunt si ele eligibile.
        var others = (await Status(December)).EligibleAssets;
        await Asset("Cântar");

        // Fara document si cu ciorna: neindeplinit, blocant, fara trecere.
        var check = await Check(December);
        Assert.Equal(CloseCheckOutcome.Failed, check.Outcome);
        var id = await Send(new GenerateDepreciationRun(December));
        Assert.Equal(CloseCheckOutcome.Failed, (await Check(December)).Outcome);
        Assert.False((await Status(December)).IsValidated);

        // Dupa validare: indeplinit, cu numarul documentului.
        await Send(new ValidateDepreciationRun(id, (await Send(new GetDepreciationRun(id))).RowVersion!));
        var done = await Status(December);
        Assert.True(done.IsValidated);
        Assert.Equal(others + 1, done.EligibleAssets);
        Assert.Equal(0, done.MissingAssets);
        Assert.Equal(CloseCheckOutcome.Ok, (await Check(December)).Outcome);

        // Un PIF cu data din noiembrie inregistrat dupa validare lasa o fisa eligibila in afara documentului.
        await Asset("Balanță");
        Assert.Equal(1, (await Status(December)).MissingAssets);
        Assert.Equal(CloseCheckOutcome.Failed, (await Check(December)).Outcome);

        // O luna fara fise de amortizat e indeplinita.
        Assert.Equal(CloseCheckOutcome.Ok, (await Check(new DateOnly(2026, 6, 1))).Outcome);
    }

    [Fact]
    public async Task The_monthly_job_drafts_the_previous_month_once_from_the_set_day()
    {
        Allow();
        await Asset("Compresor");
        await Execute("UPDATE fa.FixedAssetSettings SET DepreciationRunDay = 3 WHERE CompanyId = @CompanyId", new { Database.CompanyId });

        Assert.Null(await Send(new RunScheduledDepreciation(new DateOnly(2027, 3, 2))));
        var id = await Send(new RunScheduledDepreciation(new DateOnly(2027, 3, 3)));
        Assert.NotNull(id);
        Assert.Equal((new DateTime(2027, 2, 1), (byte)1, (byte)1), await Query<(DateTime, byte, byte)>(
            "SELECT PeriodMonth, Status, GeneratedBy FROM fa.DepreciationRun WHERE Id = @Id", new { Id = id }));
        Assert.Null(await Send(new RunScheduledDepreciation(new DateOnly(2027, 3, 20))));

        // Anulata de utilizator, ciorna nu revine; ziua 0 opreste jobul.
        await Send(new CancelDepreciationRun(id!.Value, (await Send(new GetDepreciationRun(id.Value))).RowVersion!));
        Assert.Null(await Send(new RunScheduledDepreciation(new DateOnly(2027, 3, 21))));
        await Execute("UPDATE fa.FixedAssetSettings SET DepreciationRunDay = 0 WHERE CompanyId = @CompanyId", new { Database.CompanyId });
        Assert.Null(await Send(new RunScheduledDepreciation(new DateOnly(2027, 4, 5))));
    }
}
