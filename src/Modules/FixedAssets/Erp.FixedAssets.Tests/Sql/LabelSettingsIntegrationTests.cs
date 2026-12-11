using System.Text;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Application.Register;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Formatele de eticheta, seriile numerelor de inventar si DataMatrix (02.15 M1 3.10, M2 3.10; pasul M7.7b): formatul propriu se adauga si se
/// modifica, cel livrat nu (65008), codul e unic (65017); eticheta DataMatrix se tipareste in PDF si ZPL; seria implicita e una pe fel, iar numarul
/// urmator nu scade (65018).
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class LabelSettingsIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    private async Task<long> Asset(string name, decimal value)
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'AUTO'", new { Database.CompanyId });
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-ETIC')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CJ-ETIC', N'Birou etichete', 1, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-ETIC';
            """, new { Database.CompanyId });
        var line = new AssetIntakeLineInput(name, group, null, value, 1, LocationId: location, ResponsibleEmployeeId: await Admin());
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), new DateOnly(2026, 11, 10), null, null, "Aport", null, null, false, null,
            [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 20), "Recepție", [new CommissioningMemberInput(await Admin(), true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        return intake.Lines.Single().AssetId;
    }

    [Fact]
    [Trait("Criteriu", "02.15-M2-3.10")]
    public async Task Own_label_formats_print_datamatrix_and_inventory_series_never_go_backwards()
    {
        Permissions.UnionWith([FixedAssetsPermissions.NomenclatureManage, FixedAssetsPermissions.ConfigurationView, FixedAssetsPermissions.LabelPrint,
            FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate, FixedAssetsPermissions.AssetView,
            FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage]);

        // Formatul propriu DataMatrix; codul se repeta (65017); campurile necunoscute nu trec de validare.
        var saved = await Send(new SaveLabelFormat(new LabelFormatDto(0, "ET-30-DM", "Etichetă 30 × 30 mm, DataMatrix", "DataMatrix", 30m, 30m,
            "InventoryNumber, Name", 1, false, true)));
        Assert.Equal("FA_CODE_DUPLICATE", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SaveLabelFormat(new LabelFormatDto(0, "et-30-dm",
            "Dublură", "QR", 30m, 30m, "InventoryNumber", 1, false, true))))).Code);
        var invalid = await Assert.ThrowsAsync<ErpValidationException>(() => Send(new SaveLabelFormat(new LabelFormatDto(0, "ET-X", "X", "QR", 30m, 30m,
            "InventoryNumber,Serial", 1, false, true))));
        Assert.Contains(invalid.Errors.Keys, k => k.Contains("fields", StringComparison.OrdinalIgnoreCase));

        var nomenclatures = await Send(new GetFixedAssetNomenclatures());
        var own = nomenclatures.LabelFormats.Single(f => f.Id == saved.Id);
        Assert.Equal(("InventoryNumber,Name", false), (own.Fields, own.IsSystem));
        Assert.NotNull(own.RowVersion);
        await Send(new SaveLabelFormat(own with { Name = "Etichetă metalică 30 × 30 mm", Material = 3 }));

        // Formatul livrat nu se modifica, dar se poate dezactiva si reactiva.
        var system = nomenclatures.LabelFormats.Single(f => f.Code == "ET-50x25");
        Assert.Equal("FA_SYSTEM_PROFILE_READONLY",
            (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SaveLabelFormat(system with { WidthMm = 60m })))).Code);
        var off = await Send(new SaveLabelFormat(system with { IsActive = false }));
        await Send(new SaveLabelFormat(system with { RowVersion = off.RowVersion }));

        // Eticheta DataMatrix: PDF-ul si ZPL-ul (^BX) se genereaza si se jurnalizeaza.
        var asset = await Asset("Imprimantă etichete Zebra ZD421", 4_600m);
        var pdf = await Send(new PrintAssetLabels([asset], LabelOutput.Pdf, 1, saved.Id));
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf.Content, 0, 4));
        var zpl = Encoding.UTF8.GetString((await Send(new PrintAssetLabels([asset], LabelOutput.Zpl, 1, saved.Id))).Content);
        Assert.Contains("^BXN,", zpl, StringComparison.Ordinal);
        Assert.Equal(2, await Query<int>("SELECT COUNT(*) FROM fa.AssetLabelPrint WHERE AssetId = @Asset AND LabelFormatId = @Format",
            new { Asset = asset, Format = saved.Id }));

        // Seria noua implicita o inlocuieste pe cea veche; numarul urmator nu scade (65018); prefixul se repeta (65017).
        var previous = nomenclatures.InventoryNumberSeries.Single(s => s.Kind == 1 && s.IsDefault);
        var series = await Send(new SaveInventoryNumberSeries(new InventoryNumberSeriesDto(0, 1, "MFT-", 10, 5, true, true)));
        var after = (await Send(new GetFixedAssetNomenclatures())).InventoryNumberSeries;
        Assert.True(after.Single(s => s.Id == series.Id).IsDefault);
        Assert.False(after.Single(s => s.Id == previous.Id).IsDefault);
        var mine = after.Single(s => s.Id == series.Id);
        Assert.Equal("FA_SERIES_NUMBER_BACKWARDS",
            (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SaveInventoryNumberSeries(mine with { NextNumber = 9 })))).Code);
        Assert.Equal("FA_CODE_DUPLICATE", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new SaveInventoryNumberSeries(new InventoryNumberSeriesDto(0, 1, "mft-", 1, 4, false, true))))).Code);
        await Send(new SaveInventoryNumberSeries(mine with { NextNumber = 25, Padding = 6 }));

        // Seria implicita a firmei revine la cea dinainte (celelalte teste ale clasei).
        var reverted = (await Send(new GetFixedAssetNomenclatures())).InventoryNumberSeries.Single(s => s.Id == previous.Id);
        await Send(new SaveInventoryNumberSeries(reverted with { IsDefault = true }));
        Assert.Equal(25, (await Send(new GetFixedAssetNomenclatures())).InventoryNumberSeries.Single(s => s.Id == series.Id).NextNumber);
    }
}
