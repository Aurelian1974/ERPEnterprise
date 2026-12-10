using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Application.Intakes;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>Citirile pentru unitati produse (02.15 M3.3): salvarea manuala si din import, planul pe unitati, estimarea depasita, luna amortizata.</summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class UsageReadingIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly DateOnly Day = new(2026, 11, 10);
    private static readonly DateOnly December = new(2026, 12, 1);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage,
        FixedAssetsPermissions.UsageReadingEnter, FixedAssetsPermissions.UsefulLifeOutOfRange]);

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAnyAsync<ErpException>(action)).Code;

    /// <summary>Linie de ambalare de 60.000 lei, pusa in functiune la intrare: BOOK pe unitati produse (24.000 de ore), TAX ca la grupa.</summary>
    private async Task<(long AssetId, string Number)> Machine()
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'MASUR'", new { Database.CompanyId });
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-DEP')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CLJ-DEP', N'Depozit Cluj', 2, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-DEP';
            """, new { Database.CompanyId });
        var employee = await Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });
        var unit = await Query<int>("SELECT Id FROM fa.DepreciationProfile WHERE Code = 'UNIT' AND IsSystem = 1");
        var tax = await QueryList<(int ProfileId, short Life)>("""
            SELECT gb.DepreciationProfileId, ISNULL(gb.DefaultLifeMonths, 120) FROM fa.AssetGroupBook AS gb WHERE gb.AssetGroupId = @Group AND gb.BookCode = 'TAX'
            """, new { Group = group });
        var transaction = await Query<int>("SELECT Id FROM core.TransactionType WHERE Code = 'MFI-APT' AND CompanyId IS NULL");
        var line = new AssetIntakeLineInput("Linie de ambalare", group, null, 60_000m, 1, LocationId: location, ResponsibleEmployeeId: employee,
            Books: [new AssetIntakeBookInput("BOOK", unit, 96, UnitsTotal: 24_000m), new AssetIntakeBookInput("TAX", tax[0].ProfileId, tax[0].Life)]);
        var saved = await Send(new SaveAssetIntake(null, transaction, Day, null, null, "Aport 9/2026", null, null, true, null, [line], null));
        await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion));
        var intake = await Send(new GetAssetIntake(saved.Id));
        var asset = intake.Lines.Single();
        return (asset.AssetId, asset.InventoryNumber!);
    }

    private Task<IReadOnlyList<decimal>> PlanAmounts(long assetId) => QueryList<decimal>("""
        SELECT s.Amount FROM fa.DepreciationSchedule AS s JOIN fa.AssetBook AS b ON b.Id = s.AssetBookId
        WHERE b.AssetId = @AssetId AND b.BookCode = 'BOOK' AND s.IsCurrent = 1 ORDER BY s.PeriodMonth
        """, new { AssetId = assetId });

    [Fact]
    public async Task Readings_write_the_units_plan_and_respect_the_estimate_and_the_depreciated_months()
    {
        Allow();
        var (assetId, number) = await Machine();
        Assert.Empty(await PlanAmounts(assetId));

        var month = (await Send(new GetUsageReadings(December))).Single(r => r.AssetId == assetId);
        Assert.Null(month.Units);
        Assert.Equal("24000", month.UnitsTotal);
        Assert.False(month.IsLocked);

        // Decembrie: 412 ore → 60.000 × 412 / 24.000 = 1.030,00; ianuarie din import (dupa numarul de inventar).
        Assert.Equal(1, await Send(new SaveUsageReadings([new UsageReadingInput(assetId, null, December, 412m, 9_626m)])));
        Assert.Equal([1_030.00m], await PlanAmounts(assetId));
        await Send(new SaveUsageReadings([new UsageReadingInput(null, number, December.AddMonths(1), 600m)], UsageReadingSource.Import));
        Assert.Equal([1_030.00m, 1_500.00m], await PlanAmounts(assetId));

        var saved = (await Send(new GetUsageReadings(December.AddMonths(1)))).Single(r => r.AssetId == assetId);
        Assert.Equal("600", saved.Units);
        Assert.Equal("412", saved.PreviousUnits);
        Assert.Equal("412", saved.UnitsBefore);
        Assert.Equal((byte)2, saved.Source);
        Assert.Equal("1500.00", saved.BookAmount);

        // Inlocuirea citirii lunii rescrie planul; estimarea depasita (65254) nu salveaza nimic.
        await Send(new SaveUsageReadings([new UsageReadingInput(assetId, null, December, 400m)]));
        Assert.Equal([1_000.00m, 1_500.00m], await PlanAmounts(assetId));
        Assert.Equal("FA_UNITS_EXCEED_TOTAL", await Error(() => Send(new SaveUsageReadings([new UsageReadingInput(assetId, null, December.AddMonths(2), 23_500m)]))));
        Assert.Equal(2, await Query<int>("SELECT COUNT(*) FROM fa.AssetUsageReading WHERE AssetId = @AssetId", new { AssetId = assetId }));

        // Luna dinaintea amortizarii, fisa necunoscuta (65258); luna amortizata (65259).
        Assert.Equal("FA_READING_INVALID", await Error(() => Send(new SaveUsageReadings([new UsageReadingInput(assetId, null, new DateOnly(2026, 11, 1), 10m)]))));
        Assert.Equal("FA_READING_INVALID", await Error(() => Send(new SaveUsageReadings([new UsageReadingInput(null, "NU-EXISTA", December, 10m)]))));
        await Execute("""
            INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, DepreciationDelta, UnitsDelta, MonthsDelta, DocumentType, DocumentId, CreatedBy)
            VALUES (@AssetId, 'BOOK', '20261201', 'DEPRECIATION', 1000, 400, 1, 'FixedAssets.DepreciationRun', 1, 1)
            """, new { AssetId = assetId });
        Assert.Equal("FA_READING_LOCKED", await Error(() => Send(new SaveUsageReadings([new UsageReadingInput(assetId, null, December, 300m)]))));
        Assert.True((await Send(new GetUsageReadings(December))).Single(r => r.AssetId == assetId).IsLocked);

        // Fara dreptul de citiri nu se salveaza; forma gresita e refuzata pe camp.
        Assert.Equal(CoreErrorCodes.Validation, await Error(() => Send(new SaveUsageReadings([new UsageReadingInput(assetId, null, new DateOnly(2027, 2, 3), 1m)]))));
        Permissions.Remove(FixedAssetsPermissions.UsageReadingEnter);
        await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SaveUsageReadings([new UsageReadingInput(assetId, null, December.AddMonths(2), 1m)])));
    }
}
