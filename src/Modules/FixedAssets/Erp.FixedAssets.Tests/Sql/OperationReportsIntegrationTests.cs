using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Application.Operations;
using Erp.FixedAssets.Application.Register;
using Erp.FixedAssets.Application.Reports;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Rapoartele M4 si istoricul fisei (02.15 M4 10; pasul M4.9): bunul pus in conservare apare in „Bunuri in conservare” cu regimul fiscal suspendat, in
/// „Bunuri pe responsabil” si in istoricul fisei cu numarul punerii; exportul raportului are continut. Dezactivarea regimului IFRS e refuzata cat timp
/// un document are efect numai pe IFRS (65009).
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class OperationReportsIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage,
        FixedAssetsPermissions.ConservationManage, FixedAssetsPermissions.ConfigurationView, FixedAssetsPermissions.ConfigurationManage]);

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    private async Task<long> Asset(string name, decimal value)
    {
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'BV-DEP')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'BV-DEP', N'Depozit Brașov', 1, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'BV-DEP';
            """, new { Database.CompanyId });
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'ECHIP'", new { Database.CompanyId });
        var admin = await Admin();
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), new DateOnly(2026, 11, 10), null, null, "Aport", null, null, false, null,
            [new AssetIntakeLineInput(name, group, null, value, 1, LocationId: location, ResponsibleEmployeeId: admin)], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 20), "Recepție", [new CommissioningMemberInput(admin, true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        return intake.Lines.Single().AssetId;
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A6")]
    public async Task A_conserved_asset_appears_in_the_conservation_report_by_responsible_and_in_its_history()
    {
        Allow();
        var press = await Asset("Presă hidraulică Brașov", 58_000m);
        var saved = await Send(new CreateAssetConservation(await Transaction("CNS-PUN"), new DateOnly(2026, 11, 30), null, null, new DateOnly(2027, 6, 30),
            "Linie oprită", [press]));
        var draft = await Send(new GetAssetConservation(saved.Id));
        await Send(new ValidateAssetConservation(draft.Id, draft.RowVersion));
        var number = (await Send(new GetAssetConservation(draft.Id))).Number;

        var conserved = Assert.Single(await Send(new GetConservedAssets()), r => r.Id == press);
        Assert.Equal(["TAX"], conserved.SuspendedBooks);
        Assert.Equal(new DateOnly(2026, 12, 1), conserved.SuspendedFrom);
        Assert.Equal(number, conserved.Number);
        Assert.Equal("58000.00", conserved.BookGross);

        var held = Assert.Single(await Send(new GetAssetsByResponsible(await Admin(), new DateOnly(2026, 12, 1))), r => r.Id == press);
        Assert.Equal("Depozit Brașov", held.LocationName);
        Assert.DoesNotContain(await Send(new GetAssetsByResponsible(await Admin(), new DateOnly(2026, 11, 1))), r => r.Id == press);

        var history = (await Send(new GetAsset(press))).History;
        Assert.Contains(history, h => h.MovementType == "CONSERVATION_START" && h.Number == number && h.TransactionCode == "CNS-PUN");
        Assert.Contains(history, h => h.MovementType == "INTAKE" && h.Number is not null);

        var file = await Send(new ExportFixedAssetReport(OperationReportCodes.Conservations, Format: ReportFormat.Csv));
        Assert.NotEmpty(file.Content);

        // Procesul-verbal de conservare (M4.10), cu valorile (dreptul de valori).
        Erp.Pdf.PdfSetup.Configure(null);
        var pdf = await Send(new PrintAssetConservation(draft.Id));
        Assert.Equal("application/pdf", pdf.ContentType);
        Assert.Equal((byte)0x25, pdf.Content[0]);
        Assert.StartsWith("pv-conservare-", pdf.FileName, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-65009")]
    [Trait("Criteriu", "02.15-M1-D8")]
    public async Task Ifrs_cannot_be_disabled_while_a_document_has_an_ifrs_only_effect()
    {
        Allow();
        var asset = await Asset("Server IFRS", 12_000m);
        var settings = await Send(new GetFixedAssetSettings());
        await Send(new SaveFixedAssetSettings(settings with { IfrsBookEnabled = true }));

        // Plan 5.3, punctul 8 (D8): fisa existenta primeste la activare regimul IFRS copiat din BOOK (randul cu acelasi profil si aceeasi durata, planul
        // curent si jurnalul valorilor).
        Assert.Equal("1|1|12000.00|12000.00|0", await Query<string>("""
            SELECT CONCAT(
                (SELECT COUNT(*) FROM fa.AssetBook WHERE AssetId = @Id AND BookCode = 'IFRS'), '|',
                (SELECT COUNT(*) FROM fa.AssetBook AS i JOIN fa.AssetBook AS b ON b.AssetId = i.AssetId AND b.BookCode = 'BOOK'
                 WHERE i.AssetId = @Id AND i.BookCode = 'IFRS' AND i.DepreciationProfileId = b.DepreciationProfileId AND i.UsefulLifeMonths = b.UsefulLifeMonths), '|',
                (SELECT CAST(SUM(GrossDelta) AS decimal(19,2)) FROM fa.AssetLedger WHERE AssetId = @Id AND BookCode = 'IFRS'), '|',
                (SELECT CAST(SUM(GrossDelta) AS decimal(19,2)) FROM fa.AssetLedger WHERE AssetId = @Id AND BookCode = 'BOOK'), '|',
                (SELECT COUNT(*) FROM fa.DepreciationSchedule AS s JOIN fa.AssetBook AS b ON b.Id = s.AssetBookId
                 WHERE b.AssetId = @Id AND s.IsCurrent = 1 AND b.BookCode = 'BOOK')
                - (SELECT COUNT(*) FROM fa.DepreciationSchedule AS s JOIN fa.AssetBook AS b ON b.Id = s.AssetBookId
                 WHERE b.AssetId = @Id AND s.IsCurrent = 1 AND b.BookCode = 'IFRS'));
            """, new { Id = asset }));
        await Query<int>("""
            INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, ImpairmentDelta, DocumentType, DocumentId, CreatedBy)
            VALUES (@Id, 'IFRS', '2026-12-01', 'IMPAIRMENT', 500, 'FixedAssets.AssetValueChange', 987654, 1);
            SELECT 1;
            """, new { Id = asset });
        try
        {
            var enabled = await Send(new GetFixedAssetSettings());
            var error = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SaveFixedAssetSettings(enabled with { IfrsBookEnabled = false })));
            Assert.Equal("FA_BOOK_IN_USE", error.Code);
        }
        finally
        {
            await Query<int>("DELETE FROM fa.AssetLedger WHERE DocumentId = 987654 AND BookCode = 'IFRS'; SELECT 1;");
            var current = await Send(new GetFixedAssetSettings());
            await Send(new SaveFixedAssetSettings(current with { IfrsBookEnabled = false }));
        }
    }
}
