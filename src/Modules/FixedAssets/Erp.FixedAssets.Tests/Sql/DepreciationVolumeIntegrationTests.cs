using System.Diagnostics;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>Volumul fisei AML (02.15 M3-A9): 10.000 de fise × 2 regimuri = 20.000 de linii, generate si validate sub 10 secunde. Baza proprie a clasei.</summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DepreciationVolumeIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private const int Assets = 10_000;
    private static readonly DateOnly December = new(2026, 12, 1);

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Employee() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    /// <summary>O fisa-sablon pusa in functiune prin aplicatie (cu centrul de cost), apoi clonata in SQL: fisa, regimurile, amplasarea si planul lunii.</summary>
    private async Task<long> Template()
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'MASUR'", new { Database.CompanyId });
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-DEP')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CLJ-DEP', N'Depozit Cluj', 2, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-DEP';
            """, new { Database.CompanyId });
        var costCenter = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'MF-VOL')
                INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', N'MF-VOL', N'Producție', 1);
            SELECT Id FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'MF-VOL';
            """, new { Database.CompanyId });
        var line = new AssetIntakeLineInput("Senzor", group, null, 12_000m, 1, LocationId: location, ResponsibleEmployeeId: await Employee(), CostCenterId: costCenter);
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), new DateOnly(2026, 11, 10), null, null, "Aport volum", null, null, false,
            null, [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 28), "Recepție", [new CommissioningMemberInput(await Employee(), true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        return intake.Lines.Single().AssetId;
    }

    [Fact]
    [Trait("Criteriu", "02.15-M3-A9")]
    [Trait("Category", "Volume")]
    [Trait("Category", "Performance")]
    public async Task Twenty_thousand_lines_are_generated_and_validated_in_under_ten_seconds()
    {
        Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate, FixedAssetsPermissions.AssetView,
            FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage, FixedAssetsPermissions.DepreciationView,
            FixedAssetsPermissions.DepreciationGenerate, FixedAssetsPermissions.DepreciationValidate]);
        var template = await Template();

        // Coloanele se iau din catalog, ca migrarile urmatoare sa nu strice clonarea.
        await Execute("""
            SET NOCOUNT ON;
            CREATE TABLE #N (N int NOT NULL PRIMARY KEY);
            INSERT INTO #N (N) SELECT TOP (@Count) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b;

            DECLARE @Cols nvarchar(max), @Src nvarchar(max), @Sql nvarchar(max);
            SELECT @Cols = STRING_AGG(CAST(QUOTENAME(name) AS nvarchar(max)), N',') WITHIN GROUP (ORDER BY column_id),
                   @Src = STRING_AGG(CAST(N't.' + QUOTENAME(name) AS nvarchar(max)), N',') WITHIN GROUP (ORDER BY column_id)
            FROM sys.columns WHERE object_id = OBJECT_ID(N'fa.Asset') AND is_identity = 0 AND is_computed = 0 AND system_type_id <> 189 AND name <> N'InventoryNumber';
            SET @Sql = N'INSERT INTO fa.Asset (' + @Cols + N', InventoryNumber) SELECT ' + @Src + N', CONCAT(N''VOL'', n.N) FROM fa.Asset AS t CROSS JOIN #N AS n WHERE t.Id = @T';
            EXEC sp_executesql @Sql, N'@T bigint', @T = @Template;

            CREATE TABLE #A (Id bigint NOT NULL PRIMARY KEY);
            INSERT INTO #A (Id) SELECT Id FROM fa.Asset WHERE CompanyId = @CompanyId AND InventoryNumber LIKE N'VOL%';

            SELECT @Cols = STRING_AGG(CAST(QUOTENAME(name) AS nvarchar(max)), N',') WITHIN GROUP (ORDER BY column_id),
                   @Src = STRING_AGG(CAST(N't.' + QUOTENAME(name) AS nvarchar(max)), N',') WITHIN GROUP (ORDER BY column_id)
            FROM sys.columns WHERE object_id = OBJECT_ID(N'fa.AssetBook') AND is_identity = 0 AND is_computed = 0 AND system_type_id <> 189 AND name <> N'AssetId';
            SET @Sql = N'INSERT INTO fa.AssetBook (AssetId, ' + @Cols + N') SELECT a.Id, ' + @Src + N' FROM fa.AssetBook AS t CROSS JOIN #A AS a WHERE t.AssetId = @T';
            EXEC sp_executesql @Sql, N'@T bigint', @T = @Template;

            SELECT @Cols = STRING_AGG(CAST(QUOTENAME(name) AS nvarchar(max)), N',') WITHIN GROUP (ORDER BY column_id),
                   @Src = STRING_AGG(CAST(N't.' + QUOTENAME(name) AS nvarchar(max)), N',') WITHIN GROUP (ORDER BY column_id)
            FROM sys.columns WHERE object_id = OBJECT_ID(N'fa.AssetPlacement') AND is_identity = 0 AND is_computed = 0 AND system_type_id <> 189 AND name <> N'AssetId';
            SET @Sql = N'INSERT INTO fa.AssetPlacement (AssetId, ' + @Cols + N') SELECT a.Id, ' + @Src + N' FROM fa.AssetPlacement AS t CROSS JOIN #A AS a WHERE t.AssetId = @T';
            EXEC sp_executesql @Sql, N'@T bigint', @T = @Template;

            SELECT @Cols = STRING_AGG(CAST(QUOTENAME(name) AS nvarchar(max)), N',') WITHIN GROUP (ORDER BY column_id),
                   @Src = STRING_AGG(CAST(N's.' + QUOTENAME(name) AS nvarchar(max)), N',') WITHIN GROUP (ORDER BY column_id)
            FROM sys.columns WHERE object_id = OBJECT_ID(N'fa.DepreciationSchedule') AND is_identity = 0 AND is_computed = 0 AND system_type_id <> 189
              AND name <> N'AssetBookId';
            SET @Sql = N'INSERT INTO fa.DepreciationSchedule (AssetBookId, ' + @Cols + N') SELECT nb.Id, ' + @Src + N'
                FROM fa.DepreciationSchedule AS s
                JOIN fa.AssetBook AS tb ON tb.Id = s.AssetBookId AND tb.AssetId = @T
                JOIN fa.AssetBook AS nb ON nb.BookCode = tb.BookCode
                JOIN #A AS a ON a.Id = nb.AssetId
                WHERE s.IsCurrent = 1 AND s.PeriodMonth = @Month';
            EXEC sp_executesql @Sql, N'@T bigint, @Month date', @T = @Template, @Month = '20261201';
            """, new { Database.CompanyId, Template = template, Count = Assets });

        var watch = Stopwatch.StartNew();
        var id = await Send(new GenerateDepreciationRun(December));
        var run = await Send(new GetDepreciationRun(id));
        await Send(new ValidateDepreciationRun(id, run.RowVersion!));
        watch.Stop();

        Assert.Equal(2 * (Assets + 1), await Query<int>("SELECT COUNT(*) FROM fa.DepreciationRunLine WHERE DepreciationRunId = @Id", new { Id = id }));
        Assert.Equal(2 * (Assets + 1), await Query<int>(
            "SELECT COUNT(*) FROM fa.AssetLedger WHERE DocumentType = 'FixedAssets.DepreciationRun' AND DocumentId = @Id", new { Id = id }));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"Generarea și validarea a {2 * (Assets + 1)} de linii au durat {watch.Elapsed}.");
    }
}
