using System.Diagnostics;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Reports;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Volumul rapoartelor M7.4 (02.15 M7-A8): pe 10.000 de fise cu intrarea si 11 luni de amortizare in jurnal (132.000 de randuri, clonate in SQL), balanta
/// pe grupe, situatia amortizarii si o pagina din registrul numerelor ruleaza fiecare sub 5 secunde. Baza proprie a clasei.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class RegisterReportVolumeIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private const int Assets = 10_000;
    private static readonly DateOnly January = new(2026, 1, 1);
    private static readonly DateOnly December = new(2026, 12, 1);

    [Fact]
    [Trait("Criteriu", "02.15-M7-A8")]
    [Trait("Category", "Volume")]
    [Trait("Category", "Performance")]
    public async Task Large_reports_run_in_under_five_seconds_on_ten_thousand_assets()
    {
        Permissions.UnionWith([FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.DepreciationView]);
        await Execute("""
            SET NOCOUNT ON;
            DECLARE @Group int = (SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'MASUR');
            DECLARE @Mode int = (SELECT TOP (1) Id FROM fa.AcquisitionMode ORDER BY Id);
            CREATE TABLE #N (N int NOT NULL PRIMARY KEY);
            INSERT INTO #N (N) SELECT TOP (@Count) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b;

            INSERT INTO fa.Asset (CompanyId, InventoryNumber, Name, AssetGroupId, AcquisitionModeId, Status, IntakeDate, CommissioningDate, CreatedBy)
            SELECT @CompanyId, CONCAT(N'VR', FORMAT(n.N, '000000')), CONCAT(N'Senzor ', n.N), @Group, @Mode, 2, '20260105', '20260110', 1 FROM #N AS n;

            CREATE TABLE #A (Id bigint NOT NULL PRIMARY KEY);
            INSERT INTO #A (Id) SELECT Id FROM fa.Asset WHERE CompanyId = @CompanyId AND InventoryNumber LIKE N'VR%';

            INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, GrossDelta, DocumentType, DocumentId, CreatedBy)
            SELECT a.Id, 'BOOK', '20260101', 'INTAKE', 12000, 'FixedAssets.AssetIntake', 0, 1 FROM #A AS a;
            INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, DepreciationDelta, DocumentType, DocumentId, CreatedBy)
            SELECT a.Id, 'BOOK', DATEADD(MONTH, m.M, '20260101'), 'DEPRECIATION', 125, 'FixedAssets.DepreciationRun', 0, 1
            FROM #A AS a CROSS JOIN (VALUES (1), (2), (3), (4), (5), (6), (7), (8), (9), (10), (11)) AS m (M);
            """, new { Database.CompanyId, Count = Assets });

        var watch = Stopwatch.StartNew();
        var balance = await Send(new GetAssetGroupBalance(January, December));
        var balanceTime = watch.Elapsed;
        watch.Restart();
        var statement = await Send(new GetDepreciationStatement(December));
        var statementTime = watch.Elapsed;
        watch.Restart();
        var register = await Send(new GetInventoryNumberRegister("VR", Take: 100));
        var registerTime = watch.Elapsed;

        Assert.True(balance.Rows.Sum(r => r.Assets) >= Assets);
        Assert.True(statement.Rows.Count >= Assets);
        Assert.Equal(Assets, register.TotalCount);
        Assert.True(balanceTime < TimeSpan.FromSeconds(5), $"Balanța pe grupe a durat {balanceTime}.");
        Assert.True(statementTime < TimeSpan.FromSeconds(5), $"Situația amortizării a durat {statementTime}.");
        Assert.True(registerTime < TimeSpan.FromSeconds(5), $"Registrul numerelor a durat {registerTime}.");
    }
}
