using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Application.Register;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Registrul in interfata (02.15 M2 3.1, 11; ecranele m2-01 si m2-02, pasul M2.7a): lista paginata pe server cu totalurile si filtrele rapide, fisa cu
/// regimurile, locul si istoricul din jurnal, valorile ascunse fara dreptul de valori si campurile descriptive salvate cu versiunea randului.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
[Trait("Criteriu", "02.15-M2-A10")]
public sealed class AssetRegisterUiIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly DateOnly Day = new(2026, 11, 10);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate, FixedAssetsPermissions.AssetView,
        FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.AssetEditDescriptive]);

    /// <summary>O fisa noua prin intrarea MFI-PRD validata (fara PIF), cu loc si responsabil.</summary>
    private async Task<AssetIntakeLineDto> NewAsset(string name, decimal value)
    {
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-DEP')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CLJ-DEP', N'Depozit Cluj', 2, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-DEP';
            """, new { Database.CompanyId });
        var employee = await Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'MASUR'", new { Database.CompanyId });
        var transaction = await Query<int>("SELECT Id FROM core.TransactionType WHERE Code = N'MFI-PRD' AND CompanyId IS NULL");
        var saved = await Send(new SaveAssetIntake(null, transaction, Day, null, null, "PV 12/2026", null, null, false, null,
            [new AssetIntakeLineInput(name, group, null, value, 1, LocationId: location, ResponsibleEmployeeId: employee)], null));
        var done = await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion));
        return Assert.Single((await Send(new GetAssetIntake(done.Id))).Lines);
    }

    [Fact]
    public async Task The_list_finds_the_asset_by_number_and_name_prefix_with_totals_and_quick_filter_counts()
    {
        Allow();
        var line = await NewAsset("Banc de calibrare presiune", 30_000.50m);

        var byNumber = await Send(new GetAssets(Search: line.InventoryNumber));
        var item = Assert.Single(byNumber.Items);
        Assert.Equal((line.AssetId, "Banc de calibrare presiune", "MASUR", (byte)1), (item.Id, item.Name, item.AssetGroupCode, item.Status));
        Assert.Equal(("30000.50", "0.00", "30000.50", "30000.50"), (item.BookGross, item.BookDepreciation, item.BookNet, item.TaxNet));
        Assert.Equal("Depozit Cluj", item.LocationName);
        Assert.Equal((1, "30000.50"), (byNumber.Total, byNumber.BookGross));

        // Prefixul denumirii, fara diacritice si majuscule; fisa fara PIF intra in numaratoarea filtrului rapid.
        var byName = await Send(new GetAssets(Search: "banc de CAL"));
        Assert.Contains(byName.Items, i => i.Id == line.AssetId);
        Assert.True(byName.WithoutCommissioning >= 1);
        Assert.Contains((await Send(new GetAssets(WithoutCommissioning: true, PageSize: 200))).Items, i => i.Id == line.AssetId);

        // Fisele active nu apar la cele inchise; fara dreptul de valori sumele lipsesc.
        Assert.DoesNotContain((await Send(new GetAssets(Search: line.InventoryNumber, Scope: 2))).Items, i => i.Id == line.AssetId);
        Permissions.Remove(FixedAssetsPermissions.AssetViewValues);
        var hidden = await Send(new GetAssets(Search: line.InventoryNumber));
        Assert.False(hidden.ValuesVisible);
        Assert.Null(hidden.BookGross);
        Assert.Null(Assert.Single(hidden.Items).BookGross);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M2-A9")]
    public async Task The_card_shows_the_books_placement_source_and_history_and_saves_the_descriptive_fields()
    {
        Allow();
        var line = await NewAsset("Stand de probă hidraulic", 12_000.00m);

        var card = await Send(new GetAsset(line.AssetId));
        Assert.Equal((line.InventoryNumber, (byte)1, (DateOnly?)null), (card.InventoryNumber, card.Status, card.CommissioningDate));
        Assert.Equal(["BOOK", "TAX"], card.Books.Select(b => b.BookCode));
        Assert.All(card.Books, b => Assert.Equal(("12000.00", "12000.00"), (b.GrossValue, b.NetValue)));
        Assert.Equal("Depozit Cluj", card.Placement?.LocationName);
        Assert.Equal("MFI-PRD", card.Source?.TransactionCode);
        var intake = Assert.Single(card.History);
        Assert.Equal(("12000.00", "12000.00"), (intake.BookGrossDelta, intake.TaxGrossDelta));

        var version = await Send(new SaveAssetDescriptive(line.AssetId, "Stand hidraulic 400 bar", "SN-7781", 2025, new DateOnly(2028, 11, 30),
            "Calibrat anual", card.RowVersion));
        var saved = await Send(new GetAsset(line.AssetId));
        Assert.Equal(("Stand hidraulic 400 bar", "SN-7781", (short?)2025, (DateOnly?)new DateOnly(2028, 11, 30), "Calibrat anual"),
            (saved.Name, saved.SerialNumber, saved.ManufactureYear, saved.WarrantyUntil, saved.Notes));
        Assert.Equal(version, saved.RowVersion);

        // Versiunea veche e refuzata; fisa altei firme nu exista.
        var stale = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SaveAssetDescriptive(line.AssetId, "Alt nume", null, null, null, null,
            card.RowVersion)));
        Assert.Equal(CoreErrorCodes.ConcurrencyConflict, stale.Code);
        Assert.Equal("FA_NOT_FOUND", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new GetAsset(long.MaxValue)))).Code);
    }

    [Fact]
    public async Task The_technical_data_are_core_properties_of_the_asset_checked_and_saved_with_the_card_version()
    {
        Allow();
        var line = await NewAsset("Compresor cu șurub", 15_000.00m);
        // Definitiile din Configurare › Proprietati, entitatea Asset (M2.7e): un numar obligatoriu, un text si o lista.
        var ids = (await QueryList<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.PropertyDefinition WHERE EntityType = 'Asset' AND CodeKey = N'PUTERE_KW')
            BEGIN
                INSERT INTO core.PropertyDefinition (EntityType, Code, Name, DataType, Section, SortOrder, IsRequired, CreatedBy)
                VALUES ('Asset', N'PUTERE_KW', N'Putere (kW)', 2, N'Date tehnice', 10, 1, 1),
                       ('Asset', N'PRODUCATOR', N'Producător', 1, N'Date tehnice', 20, 0, 1),
                       ('Asset', N'CLASA_PROT', N'Clasă de protecție', 5, N'Siguranță', 30, 0, 1);
                INSERT INTO core.PropertyOption (PropertyDefinitionId, Code, Label, SortOrder, CreatedBy)
                SELECT Id, N'IP54', N'IP54', 10, 1 FROM core.PropertyDefinition WHERE EntityType = 'Asset' AND CodeKey = N'CLASA_PROT';
            END;
            SELECT Id FROM core.PropertyDefinition WHERE EntityType = 'Asset' AND CodeKey IN (N'PUTERE_KW', N'PRODUCATOR', N'CLASA_PROT') ORDER BY SortOrder;
            """)).ToList();
        var (power, maker, protection) = (ids[0], ids[1], ids[2]);
        var option = await Query<int>("SELECT Id FROM core.PropertyOption WHERE PropertyDefinitionId = @Id", new { Id = protection });

        var card = await Send(new GetAsset(line.AssetId));
        Assert.NotNull(card.TechnicalData);
        Assert.Contains(card.TechnicalData.Definitions, d => d.Id == power && d.IsRequired && d.DataType == 2);
        Assert.Contains(card.TechnicalData.Options, o => o.Id == option);
        Assert.Empty(card.TechnicalData.Values);

        // Regulile Nucleului: proprietatea obligatorie lipsa si numarul invalid se resping pe cheia proprietatii; nimic nu se salveaza.
        var missing = await Assert.ThrowsAsync<ErpValidationException>(() => Send(new SaveAssetTechnicalData(line.AssetId,
            [new EntityPropertyValue(maker, ValueText: "Atlas")], card.RowVersion)));
        Assert.True(missing.Errors.ContainsKey($"properties.{power}"));
        var invalid = await Assert.ThrowsAsync<ErpValidationException>(() => Send(new SaveAssetTechnicalData(line.AssetId,
            [new EntityPropertyValue(power, ValueText: "mult")], card.RowVersion)));
        Assert.True(invalid.Errors.ContainsKey($"properties.{power}"));

        var version = await Send(new SaveAssetTechnicalData(line.AssetId,
            [new EntityPropertyValue(power, ValueNumber: "37.5"), new EntityPropertyValue(maker, ValueText: " Atlas Copco "), new EntityPropertyValue(protection, ValueOptionId: option)],
            card.RowVersion));
        var saved = await Send(new GetAsset(line.AssetId));
        Assert.Equal(version, saved.RowVersion);
        Assert.Equal(("37.5", "Atlas Copco", (int?)option), (saved.TechnicalData!.Values.Single(v => v.PropertyDefinitionId == power).ValueNumber,
            saved.TechnicalData.Values.Single(v => v.PropertyDefinitionId == maker).ValueText,
            saved.TechnicalData.Values.Single(v => v.PropertyDefinitionId == protection).ValueOptionId));

        // Inlocuirea: valorile netrimise dispar; versiunea veche a fisei e refuzata.
        await Send(new SaveAssetTechnicalData(line.AssetId, [new EntityPropertyValue(power, ValueNumber: "40")], version));
        Assert.Single((await Send(new GetAsset(line.AssetId))).TechnicalData!.Values);
        var stale = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SaveAssetTechnicalData(line.AssetId,
            [new EntityPropertyValue(power, ValueNumber: "41")], version)));
        Assert.Equal(CoreErrorCodes.ConcurrencyConflict, stale.Code);
    }

    [Fact]
    public async Task Labels_print_as_pdf_or_zpl_in_the_group_format_and_every_print_is_logged()
    {
        Allow();
        Permissions.Add(FixedAssetsPermissions.LabelPrint);
        Erp.Pdf.PdfSetup.Configure(null);
        var line = await NewAsset("Osciloscop digital", 9_000.00m);

        // Prima tiparire: PDF in formatul grupei (ET-50x25, Code 128), jurnalizata ca tiparire.
        var pdf = await Send(new PrintAssetLabels([line.AssetId]));
        Assert.Equal(("application/pdf", $"eticheta-{line.InventoryNumber!.Replace(' ', '-')}.pdf"), (pdf.ContentType, pdf.FileName));
        Assert.Equal("%PDF"u8.ToArray(), pdf.Content[..4]);

        // A doua: ZPL cu 3 exemplare, retiparire; jurnalul are cel mai nou rand primul.
        var zpl = await Send(new PrintAssetLabels([line.AssetId], LabelOutput.Zpl, 3));
        var text = System.Text.Encoding.UTF8.GetString(zpl.Content);
        Assert.Contains($"^FD{line.InventoryNumber}^FS", text, StringComparison.Ordinal);
        Assert.Contains("^PQ3^XZ", text, StringComparison.Ordinal);
        var history = await Send(new GetAssetLabelHistory(line.AssetId));
        Assert.Equal([((byte)2, (short)3, true), ((byte)1, (short)1, false)], history.Select(h => (h.Output, h.Copies, h.IsReprint)));
        Assert.All(history, h => Assert.Equal("ET-50x25", h.LabelFormatCode));

        // Fisa inexistenta e refuzata fara jurnal; fara dreptul de etichete, tiparirea e interzisa.
        Assert.Equal("FA_NOT_FOUND", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new PrintAssetLabels([line.AssetId, long.MaxValue])))).Code);
        Assert.Equal(2, (await Send(new GetAssetLabelHistory(line.AssetId))).Count);
        Assert.Equal("copies", Assert.Single((await Assert.ThrowsAsync<ErpValidationException>(() => Send(new PrintAssetLabels([line.AssetId], Copies: 0)))).Errors.Keys));
        Permissions.Remove(FixedAssetsPermissions.LabelPrint);
        Assert.Equal(ErpErrorKind.Forbidden, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new PrintAssetLabels([line.AssetId])))).Kind);
    }
}
