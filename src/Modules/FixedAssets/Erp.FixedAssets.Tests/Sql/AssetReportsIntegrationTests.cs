using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Application.Reports;
using Erp.FixedAssets.Domain;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Rapoartele partii M2 (02.15 M2 10, pasul M2.7f): fisele fara PIF cu vechimea, garantiile care expira in fereastra ceruta, intrarile in perioada pe mod de
/// obtinere si grupa (stornarea scade la data ei) si exportul prin motorul comun.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
[Trait("Criteriu", "02.15-M2-A10")]
public sealed class AssetReportsIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static DateOnly Today => BusinessDay.Today(TimeProvider.System);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate, FixedAssetsPermissions.IntakeReverse,
        FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues]);

    /// <summary>O intrare MFI-PRD validata (fara PIF) cu o fisa in grupa MASUR.</summary>
    private async Task<(long IntakeId, AssetIntakeLineDto Line, byte[] RowVersion)> NewAsset(string name, decimal value, DateOnly date, DateOnly? warranty = null)
    {
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-DEP')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CLJ-DEP', N'Depozit Cluj', 2, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-DEP';
            """, new { Database.CompanyId });
        var employee = await Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'MASUR'", new { Database.CompanyId });
        var transaction = await Query<int>("SELECT Id FROM core.TransactionType WHERE Code = N'MFI-PRD' AND CompanyId IS NULL");
        var saved = await Send(new SaveAssetIntake(null, transaction, date, null, null, "PV raport", null, null, false, null,
            [new AssetIntakeLineInput(name, group, null, value, 1, LocationId: location, ResponsibleEmployeeId: employee, WarrantyUntil: warranty)], null));
        var done = await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion));
        var intake = await Send(new GetAssetIntake(done.Id));
        return (done.Id, Assert.Single(intake.Lines), intake.RowVersion);
    }

    [Fact]
    public async Task Assets_without_commissioning_show_their_age_and_hide_values_without_the_right()
    {
        Allow();
        var date = new DateOnly(2026, 11, 3);
        var (_, line, _) = await NewAsset("Linie de etichetare", 18_000.00m, date);

        var row = Assert.Single(await Send(new GetAssetsWithoutCommissioning()), r => r.Id == line.AssetId);
        Assert.Equal((line.InventoryNumber, Today.DayNumber - date.DayNumber, "MFI-PRD", "18000.00"),
            (row.InventoryNumber, row.AgeDays, row.TransactionCode, row.BookGross));

        // Pragul de vechime: peste varsta fisei, ea nu mai apare.
        Assert.DoesNotContain(await Send(new GetAssetsWithoutCommissioning(row.AgeDays + 1)), r => r.Id == line.AssetId);

        Permissions.Remove(FixedAssetsPermissions.AssetViewValues);
        Assert.Null(Assert.Single(await Send(new GetAssetsWithoutCommissioning()), r => r.Id == line.AssetId).BookGross);
    }

    [Fact]
    public async Task Expiring_warranties_are_those_inside_the_window()
    {
        Allow();
        var (_, soon, _) = await NewAsset("Imprimantă de etichete", 6_000.00m, new DateOnly(2026, 11, 4), Today.AddDays(10));
        var (_, later, _) = await NewAsset("Cântar de platformă", 7_000.00m, new DateOnly(2026, 11, 4), Today.AddDays(90));

        var rows = await Send(new GetExpiringWarranties());
        var row = Assert.Single(rows, r => r.Id == soon.AssetId);
        Assert.Equal((Today.AddDays(10), 10), (row.WarrantyUntil, row.DaysLeft));
        Assert.DoesNotContain(rows, r => r.Id == later.AssetId);
        Assert.Contains(await Send(new GetExpiringWarranties(120)), r => r.Id == later.AssetId);
        Assert.Equal("days", Assert.Single((await Assert.ThrowsAsync<ErpValidationException>(() => Send(new GetExpiringWarranties(0)))).Errors.Keys));
    }

    [Fact]
    public async Task Intakes_in_period_are_grouped_by_mode_and_group_and_a_reversal_counts_at_its_date()
    {
        Allow();
        var day = new DateOnly(2026, 11, 12);
        var before = await Send(new GetAssetIntakeSummary(day, day));
        var (kept, _, _) = await NewAsset("Banc de testare", 10_000.00m, day);
        var (reversed, _, version) = await NewAsset("Dispozitiv de măsură", 2_500.50m, day);

        var summary = await Send(new GetAssetIntakeSummary(day, day));
        Assert.Equal(before.Assets + 2, summary.Assets);
        Assert.Equal(decimal.Parse(before.Value, System.Globalization.CultureInfo.InvariantCulture) + 12_500.50m,
            decimal.Parse(summary.Value, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Contains(summary.Rows, r => r.AssetGroupCode == "MASUR");

        // Stornarea pe 20.11 nu schimba ziua intrarii, dar scade in perioada care o cuprinde; intrarea pastrata ramane.
        await Send(new ReverseAssetIntake(reversed, new DateOnly(2026, 11, 20), "Bun returnat", version));
        Assert.Equal(summary.Assets, (await Send(new GetAssetIntakeSummary(day, day))).Assets);
        var reversal = await Send(new GetAssetIntakeSummary(new DateOnly(2026, 11, 20), new DateOnly(2026, 11, 20)));
        var minus = Assert.Single(reversal.Rows);
        Assert.Equal((-1, "-2500.50"), (minus.Assets, minus.Value));
        Assert.True(kept > 0);

        // Raportul de valori cere dreptul de valori; exportul trece prin motorul comun.
        var file = await Send(new ExportFixedAssetReport(AssetReportCodes.Intakes, From: day, To: day, Format: ReportFormat.Csv));
        Assert.StartsWith("intrari-mf-20261112-20261112", file.FileName, StringComparison.Ordinal);
        Assert.NotEmpty(file.Content);
        Permissions.Remove(FixedAssetsPermissions.AssetViewValues);
        await Assert.ThrowsAnyAsync<ErpException>(() => Send(new GetAssetIntakeSummary(day, day)));
    }
}
