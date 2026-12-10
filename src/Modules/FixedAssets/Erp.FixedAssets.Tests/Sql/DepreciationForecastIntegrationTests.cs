using System.Globalization;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Constructions;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Proiectia amortizarii (02.15 M3.8, ecranul m3-05): planul curent al fiselor pe luni si ani, investitia in curs cu data PIF estimata adaugata cu valoarea
/// nedecontata, totalurile calculate pe server si aceleasi sume prin IDepreciationForecast. Baza proprie a clasei; valoarea acumulata a investitiei se scrie direct.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DepreciationForecastIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly DateOnly December = new(2026, 12, 1);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage,
        FixedAssetsPermissions.ConstructionManage, FixedAssetsPermissions.ForecastView]);

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Group(string code) => Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = @Code",
        new { Database.CompanyId, Code = code });

    private static decimal Amount(string text) => decimal.Parse(text, CultureInfo.InvariantCulture);

    private async Task Asset(string name)
    {
        var employee = await Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-PRJ')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CLJ-PRJ', N'Depozit Cluj', 2, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-PRJ';
            """, new { Database.CompanyId });
        var line = new AssetIntakeLineInput(name, await Group("MASUR"), null, 24_000m, 1, LocationId: location, ResponsibleEmployeeId: employee);
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), new DateOnly(2026, 11, 10), null, null, "Aport " + name, null, null, false,
            null, [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 28), "Recepție", [new CommissioningMemberInput(employee, true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
    }

    [Fact]
    public async Task The_forecast_sums_the_current_plans_and_adds_the_construction_from_its_estimated_date()
    {
        Allow();
        await Asset("Cântar proiecție");
        var planned = await Query<decimal>("""
            SELECT SUM(s.Amount) FROM fa.DepreciationSchedule s JOIN fa.AssetBook b ON b.Id = s.AssetBookId JOIN fa.Asset a ON a.Id = b.AssetId
            WHERE a.CompanyId = @CompanyId AND b.BookCode = 'BOOK' AND s.IsCurrent = 1 AND s.PeriodMonth BETWEEN '2026-12-01' AND '2028-11-01'
            """, new { Database.CompanyId });
        Assert.True(planned > 0m);

        var project = await Query<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'PROJECT', N'PRJ-PROI', N'Hală', 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId });
        var hall = await Send(new SaveConstruction(null, "Hală depozitare", new DateOnly(2026, 10, 1), await Group("INC"), project, await Group("CLAD"), null,
            500_000m));
        await Execute("UPDATE fa.ConstructionInProgress SET AccumulatedAmount = 120000 WHERE Id = @Id", new { hall.Id });

        // Fara data estimata investitia apare (pentru completarea datei), dar nu intra in sume.
        var plansOnly = await Send(new GetDepreciationForecast(December, 2, AssetBooks.Book, true));
        var undated = Assert.Single(plansOnly.Constructions);
        Assert.Equal((null, "0.00"), (undated.EstimatedCommissioningDate, undated.AmountInHorizon));
        Assert.Equal((new DateOnly(2027, 12, 1), new DateOnly(2028, 11, 1)), (plansOnly.Years[1].Start, plansOnly.Years[1].End));
        Assert.Equal(planned, plansOnly.Years.Sum(y => Amount(y.Total)));
        Assert.Equal(24, plansOnly.Months.Count);
        Assert.Equal(Amount(plansOnly.Years[0].Plan), plansOnly.Months.Take(12).Sum(m => Amount(m.Plan)));

        await Send(new SetConstructionEstimatedCommissioning(hall.Id, new DateOnly(2027, 3, 15)));
        var forecast = await Send(new GetDepreciationForecast(December, 2, AssetBooks.Book, true));
        var construction = Assert.Single(forecast.Constructions);
        Assert.Equal(("120000.00", false), (construction.OpenAmount, construction.MissingLife));
        Assert.True(construction.FirstMonth >= new DateOnly(2027, 3, 1));
        var cip = Amount(construction.AmountInHorizon);
        Assert.True(cip > 0m && cip < 120_000m);
        Assert.Equal(cip, forecast.Months.Sum(m => Amount(m.Construction)));
        Assert.All(forecast.Months.Where(m => m.PeriodMonth < construction.FirstMonth), m => Assert.Equal(0m, Amount(m.Construction)));
        Assert.Equal(planned + cip, forecast.Years.Sum(y => Amount(y.Total)));
        Assert.Equal(planned, forecast.Groups.Sum(g => Amount(g.Amount)));

        // Fara investitii, si prin contractul pentru buget si F5 cu aceleasi sume.
        Assert.Equal(planned, (await Send(new GetDepreciationForecast(December, 2, AssetBooks.Book, false))).Years.Sum(y => Amount(y.Total)));
        IReadOnlyList<DepreciationForecastRowDto> rows = [];
        await InTransaction(async sp => rows = await sp.GetRequiredService<IDepreciationForecast>().ForecastAsync(
            new DepreciationForecastRequestDto(Database.CompanyId, December, 24, AssetBooks.Book, true, false), Ct));
        Assert.Equal(planned + cip, rows.Sum(r => r.Amount));

        // Data stearsa scoate investitia din proiectie.
        await Send(new SetConstructionEstimatedCommissioning(hall.Id, null));
        var cleared = await Send(new GetDepreciationForecast(December, 2, AssetBooks.Book, true));
        Assert.Equal((null, "0.00"), (cleared.Constructions.Single().EstimatedCommissioningDate, cleared.Constructions.Single().AmountInHorizon));
        Assert.Equal(planned, cleared.Years.Sum(y => Amount(y.Total)));
    }
}
