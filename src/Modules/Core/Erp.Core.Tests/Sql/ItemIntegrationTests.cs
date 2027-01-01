using Erp.Core.Application.Items;
using Erp.Core.Application.Organization;
using Erp.Core.Application.Partners;
using Erp.Core.Contracts;

namespace Erp.Core.Tests.Sql;

/// <summary>Articolele si nomenclatoarele lor (02.01, 3.3 si 3.5) pe SQL Server real, in baza testelor de parteneri.</summary>
public sealed partial class PartnerIntegrationTests
{
    private async Task<ItemLookupsDto> ItemLookups() => await Send(new GetItemLookups());

    private static string ItemCode() => "I" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    private async Task<SaveItem> NewItem(string? code, string name, byte type = 1, bool stockable = true)
    {
        var lookups = await ItemLookups();
        var set = lookups.UomSets.Single(s => s.Code == "BUC");
        var vat = lookups.VatRates.Single(v => v.Code == "S21");
        return new SaveItem(null, code, name, type, set.Id, vat.Id, null, null, null, stockable, null, null, null, null, null, true, null);
    }

    /// <summary>Un EAN-13 valid (cifra de control GS1), diferit la fiecare apel.</summary>
    private static string NewEan13()
    {
        var body = "594" + Random.Shared.NextInt64(100_000_000, 999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        for (var control = 0; control <= 9; control++)
        {
            if (Erp.Core.Domain.Barcodes.Gs1CheckDigit(body + control))
            {
                return body + control;
            }
        }

        throw new InvalidOperationException();
    }

    [Fact]
    public async Task Shipped_vat_rates_units_and_uom_sets_follow_the_current_law_and_unece_codes()
    {
        var lookups = await ItemLookups();
        var current = lookups.VatRates.Where(v => v.ValidTo is null && v.Category == "S").Select(v => (v.Code, v.Percent, v.ValidFrom)).ToList();
        Assert.Contains(("S21", "21.00", new DateOnly(2025, 8, 1)), current);
        Assert.Contains(("R11", "11.00", new DateOnly(2025, 8, 1)), current);
        Assert.Equal(new DateOnly(2025, 7, 31), lookups.VatRates.Single(v => v.Code == "S19").ValidTo);
        Assert.Equal("H87", lookups.Units.Single(u => u.Code == "buc").UneceCode);

        var drinks = lookups.UomSets.Single(s => s.Code == "BAUT05");
        Assert.Equal(["1", "6", "24", "480"], drinks.Lines.Select(l => l.FactorToBase));
        Assert.Single(drinks.Lines, l => l.IsBase);
    }

    [Fact]
    public async Task Vat_rates_are_added_with_a_validity_and_a_used_rate_can_only_be_closed()
    {
        var code = "T" + Random.Shared.Next(100, 999);
        await Send(new SaveVatRates([new VatRateInput(null, code, "Test", "24.00", "S", new DateOnly(2027, 1, 1), null, null)]));
        var lookups = await ItemLookups();
        var rate = lookups.VatRates.Single(v => v.Code == code);

        var overlap = await Assert.ThrowsAsync<ErpException>(() =>
            Send(new SaveVatRates([new VatRateInput(null, code, "Suprapusă", "25.00", "S", new DateOnly(2027, 6, 1), null, null)])));
        Assert.Equal("CORE_INVALID_REFERENCE", overlap.Code);

        var zeroCategory = await Assert.ThrowsAsync<ErpValidationException>(() =>
            Send(new SaveVatRates([new VatRateInput(null, code + "Z", "Scutit", "5.00", "E", new DateOnly(2027, 1, 1), null, null)])));
        Assert.Contains(zeroCategory.Errors.Keys, k => k.EndsWith("percent", StringComparison.Ordinal));

        // Folosita de un articol: procentul nu se mai schimba, dar cota se poate inchide.
        var item = await NewItem(ItemCode(), "Cu cota test");
        await Send(item with { DefaultVatRateId = rate.Id });
        rate = (await ItemLookups()).VatRates.Single(v => v.Id == rate.Id);
        var changed = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveVatRates([new VatRateInput(rate.Id, rate.Code, rate.Name, "23.00", "S",
            rate.ValidFrom, null, rate.RowVersion)])));
        Assert.Equal("CORE_ENTITY_IN_USE", changed.Code);
        await Send(new SaveVatRates([new VatRateInput(rate.Id, rate.Code, rate.Name, rate.Percent, "S", rate.ValidFrom, new DateOnly(2027, 12, 31), rate.RowVersion)]));
        Assert.Equal(new DateOnly(2027, 12, 31), (await ItemLookups()).VatRates.Single(v => v.Id == rate.Id).ValidTo);
    }

    [Fact]
    public async Task Vat_rate_referenced_by_a_document_of_another_module_keeps_its_percent()
    {
        var code = "D" + Random.Shared.Next(100, 999);
        await Send(new SaveVatRates([new VatRateInput(null, code, "Doc", "9.00", "S", new DateOnly(2028, 1, 1), null, null)]));
        var rate = (await ItemLookups()).VatRates.Single(v => v.Code == code);

        // Ca o linie de factura de furnizor (purch): o cheie straina catre core.VatRate, fara articol cu cota implicita.
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(database.ConnectionString);
        await Dapper.SqlMapper.ExecuteAsync(connection, """
            IF OBJECT_ID(N'dbo.TestVatDocumentLine') IS NULL
                CREATE TABLE dbo.TestVatDocumentLine (Id int IDENTITY PRIMARY KEY, VatRateId int NOT NULL REFERENCES core.VatRate (Id));
            INSERT INTO dbo.TestVatDocumentLine (VatRateId) VALUES (@Id);
            """, new { rate.Id });

        var changed = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveVatRates([new VatRateInput(rate.Id, rate.Code, rate.Name, "11.00", "S",
            rate.ValidFrom, null, rate.RowVersion)])));
        Assert.Equal("CORE_ENTITY_IN_USE", changed.Code);
        await Send(new SaveVatRates([new VatRateInput(rate.Id, rate.Code, "Doc redenumită", rate.Percent, "S", rate.ValidFrom, null, rate.RowVersion)]));
    }

    [Fact]
    public async Task Units_have_unique_unece_codes_and_sets_have_one_base_that_items_follow()
    {
        // Un cod din lista EN 16931 (core.UneceUnit, 50059) nefolosit inca de nicio UM.
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(database.ConnectionString);
        var unece = await Dapper.SqlMapper.ExecuteScalarAsync<string>(connection, """
            SELECT TOP (1) u.Code FROM core.UneceUnit AS u
            WHERE NOT EXISTS (SELECT 1 FROM core.UnitOfMeasure AS m WHERE m.UneceCode = u.Code) AND LEN(u.Code) = 3
            ORDER BY NEWID();
            """) ?? throw new InvalidOperationException("Niciun cod UN/ECE liber.");
        await Send(new SaveUnitsOfMeasure([new UnitOfMeasureInput(null, "u" + unece, "Unitate test", unece, true, null)]));
        var duplicate = await Assert.ThrowsAsync<ErpException>(() =>
            Send(new SaveUnitsOfMeasure([new UnitOfMeasureInput(null, "x" + unece, "Altă unitate", unece, true, null)])));
        Assert.Equal("CORE_DUPLICATE_CODE", duplicate.Code);

        var lookups = await ItemLookups();
        var piece = lookups.Units.Single(u => u.UneceCode == "H87").Id;
        var box = lookups.Units.Single(u => u.UneceCode == "XBX").Id;
        var twoBases = await Assert.ThrowsAsync<ErpValidationException>(() => Send(new SaveUomSet(null, "S" + unece, "Două baze",
            true, [new UomLineDto(piece, "1", true, false, false, false), new UomLineDto(box, "1", true, false, false, false)], null)));
        Assert.Contains("lines", twoBases.Errors.Keys);

        var set = await Send(new SaveUomSet(null, "S" + unece, "Bax 12", true,
            [new UomLineDto(piece, "1", true, false, false, true), new UomLineDto(box, "12", false, true, true, false)], null));
        var item = await Send((await NewItem(ItemCode(), "În set nou")) with { UomSetId = set.Id });
        Assert.Equal(piece, (await Send(new GetItem(item.Id))).BaseUomId);

        // Baza setului devine baxul: articolele din set o urmeaza.
        var saved = (await ItemLookups()).UomSets.Single(s => s.Id == set.Id);
        await Send(new SaveUomSet(set.Id, saved.Code, saved.Name, true, [new UomLineDto(box, "1", true, true, true, true)], saved.RowVersion));
        Assert.Equal(box, (await Send(new GetItem(item.Id))).BaseUomId);
    }

    [Fact]
    [Trait("Criteriu", "02.01-N1.1")]
    public async Task Set_of_a_used_item_keeps_its_units_factors_and_base_but_accepts_new_units()
    {
        var lookups = await ItemLookups();
        var piece = lookups.Units.Single(u => u.UneceCode == "H87").Id;
        var box = lookups.Units.Single(u => u.UneceCode == "XBX").Id;
        var pack = lookups.Units.First(u => u.Id != piece && u.Id != box).Id;
        var code = "U" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var set = await Send(new SaveUomSet(null, code, "Bax 6", true,
            [new UomLineDto(piece, "1", true, false, false, true), new UomLineDto(box, "6", false, true, true, false)], null));
        var item = await Send((await NewItem(ItemCode(), "Folosit în documente")) with { UomSetId = set.Id });
        await using (var connection = new Microsoft.Data.SqlClient.SqlConnection(database.ConnectionString))
            await Dapper.SqlMapper.ExecuteAsync(connection, "UPDATE core.Item SET FirstUsedAt = SYSUTCDATETIME() WHERE Id = @id;", new { id = item.Id });

        async Task<byte[]> Version() => (await ItemLookups()).UomSets.Single(s => s.Id == set.Id).RowVersion;
        var factor = await Assert.ThrowsAsync<ErpException>(async () => await Send(new SaveUomSet(set.Id, code, "Bax 6", true,
            [new UomLineDto(piece, "1", true, false, false, true), new UomLineDto(box, "12", false, true, true, false)], await Version())));
        Assert.Equal("CORE_UOM_FACTOR_LOCKED", factor.Code);
        var removed = await Assert.ThrowsAsync<ErpException>(async () => await Send(new SaveUomSet(set.Id, code, "Bax 6", true,
            [new UomLineDto(piece, "1", true, true, true, true)], await Version())));
        Assert.Equal("CORE_UOM_FACTOR_LOCKED", removed.Code);
        var rebased = await Assert.ThrowsAsync<ErpException>(async () => await Send(new SaveUomSet(set.Id, code, "Bax 6", true,
            [new UomLineDto(box, "1", true, true, true, true), new UomLineDto(piece, "0.166667", false, false, false, false)], await Version())));
        Assert.Equal("CORE_UOM_FACTOR_LOCKED", rebased.Code);

        // O UM noua si implicitele schimbate se accepta; baza articolului ramane bucata.
        await Send(new SaveUomSet(set.Id, code, "Bax 6", true,
            [new UomLineDto(piece, "1", true, true, false, true), new UomLineDto(box, "6", false, false, true, false), new UomLineDto(pack, "3", false, false, false, false)],
            await Version()));
        Assert.Equal(piece, (await Send(new GetItem(item.Id))).BaseUomId);
    }

    [Fact]
    [Trait("Criteriu", "02.01-N1.3")]
    public async Task Variant_axis_slots_fill_in_order_and_item_unit_exceptions_keep_one_default_per_circuit()
    {
        var tag = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var list = await Send(new SaveValueList(null, "L" + tag, "Mărimi " + tag, null, true, null));
        var value = (await Send(new SaveValueListValue(null, list.Id, null, "M", "M", null, 1, true, null))).Id;
        var item = await Send(await NewItem(ItemCode(), "Sloturi în ordine"));
        var lookups = await ItemLookups();
        var box = lookups.Units.Single(u => u.UneceCode == "XBX").Id;
        var other = lookups.Units.First(u => u.UneceCode != "XBX" && u.UneceCode != "H87").Id;

        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(database.ConnectionString);
        // Slotul 2 fara slotul 1 e refuzat de baza, nu doar de proceduri.
        var slots = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => Dapper.SqlMapper.ExecuteAsync(connection,
            "INSERT INTO core.ItemVariant (ItemId, Code, Name, Axis2ValueId, CreatedBy) VALUES (@item, @code, N'Slot sărit', @value, 1);",
            new { item = item.Id, code = "V" + tag, value }));
        Assert.Contains("CK_ItemVariant_Slots", slots.Message, StringComparison.Ordinal);

        // Doua exceptii de UM implicite pe acelasi circuit sunt refuzate de indexul filtrat, ca pe liniile setului.
        var defaults = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => Dapper.SqlMapper.ExecuteAsync(connection,
            "INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase, IsDefaultSales) VALUES (@item, @box, 6, 1), (@item, @other, 12, 1);",
            new { item = item.Id, box, other }));
        Assert.Contains("UX_ItemUom_Sales", defaults.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Criteriu", "02.01-N1.4")]
    public async Task Item_nc8_code_has_eight_digits_and_units_use_an_accepted_unece_code()
    {
        var item = await Send(await NewItem(ItemCode(), "NC8 în bază"));
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(database.ConnectionString);
        var nc8 = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => Dapper.SqlMapper.ExecuteAsync(connection,
            "UPDATE core.Item SET CnCode = '1234' WHERE Id = @id;", new { id = item.Id }));
        Assert.Contains("CK_Item_CnCode", nc8.Message, StringComparison.Ordinal);
        var unece = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => Dapper.SqlMapper.ExecuteAsync(connection,
            "INSERT INTO core.UnitOfMeasure (Code, Name, UneceCode, CreatedBy) VALUES (@code, N'Fără cod UN/ECE', 'Q9Z', 1);",
            new { code = "U" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant() }));
        Assert.Contains("FK_UnitOfMeasure_UneceUnit", unece.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Item_groups_form_a_tree_without_cycles_and_search_includes_subgroups()
    {
        var root = await Send(new SaveItemGroup(null, ItemCode(), "Băuturi", null, 10, true, null));
        var child = await Send(new SaveItemGroup(null, ItemCode(), "Ape minerale", root.Id, 10, true, null));
        var groups = (await ItemLookups()).Groups;
        var rootGroup = groups.Single(g => g.Id == root.Id);
        var cycle = await Assert.ThrowsAsync<ErpException>(() =>
            Send(new SaveItemGroup(root.Id, rootGroup.Code, rootGroup.Name, child.Id, 10, true, rootGroup.RowVersion)));
        Assert.Equal("CORE_INVALID_REFERENCE", cycle.Code);

        var prefix = "Z" + Guid.NewGuid().ToString("N")[..6];
        await Send((await NewItem(ItemCode(), prefix + " Apă minerală 0,5 L")) with { ItemGroupId = child.Id });
        var found = await Send(new SearchItems(ItemGroupId: root.Id));
        Assert.Contains(found.Items, i => i.Name.StartsWith(prefix, StringComparison.Ordinal));

        var inUse = await Assert.ThrowsAsync<ErpException>(() =>
            Send(new SaveItemGroup(child.Id, groups.Single(g => g.Id == child.Id).Code, "Ape minerale", root.Id, 10, false, groups.Single(g => g.Id == child.Id).RowVersion)));
        Assert.Equal("CORE_ENTITY_IN_USE", inUse.Code);
    }

    /// <summary>R312: selectorul comun gaseste si articolele nestocabile, dupa cuvinte in orice ordine, si numai pe cele active.</summary>
    [Fact]
    public async Task Variants_are_found_by_words_with_stockable_expense_or_all_items()
    {
        var prefix = "Q" + Guid.NewGuid().ToString("N")[..6];
        var goods = await Send(await NewItem(ItemCode(), prefix + " Pixuri albastre 100%"));
        var expense = await Send(await NewItem(ItemCode(), prefix + " Rechizite albăstrele", type: 6, stockable: false));
        await Send((await NewItem(ItemCode(), prefix + " Rechizite vechi", type: 6, stockable: false)) with { IsActive = false });

        async Task<int[]> Found(string text, bool? stockable = null) =>
            [.. (await Send(new SearchItemVariants(text, stockable))).Select(v => v.ItemId).Order()];
        Assert.Equal(new[] { goods.Id, expense.Id }.Order(), await Found(prefix));
        Assert.Equal([goods.Id], await Found(prefix, stockable: true));
        Assert.Equal([expense.Id], await Found(prefix, stockable: false));
        Assert.Equal([expense.Id], await Found("ALBASTRELE " + prefix.ToLowerInvariant()));
        Assert.Equal([goods.Id], await Found(prefix + " 100%"));
        Assert.Empty(await Found(prefix + " _ixuri"));

        var option = Assert.Single(await Send(new SearchItemVariants(prefix, false)));
        Assert.Equal((prefix + " Rechizite albăstrele", false), (option.Name, option.IsStockable));
        Assert.Equal(option.Id, Assert.Single((await Send(new GetItemVariants(expense.Id))).Variants).Id);
    }

    [Fact]
    public async Task Items_get_codes_validate_type_rules_and_are_found_by_name_code_or_barcode()
    {
        var prefix = "Y" + Guid.NewGuid().ToString("N")[..6];
        var first = await Send(await NewItem(null, prefix + " Sirop fructe"));
        var detail = await Send(new GetItem(first.Id));
        Assert.StartsWith("A-", detail.Code, StringComparison.Ordinal);

        var duplicate = await Assert.ThrowsAsync<ErpException>(async () => await Send(await NewItem(detail.Code.ToLowerInvariant(), "Altul")));
        Assert.Equal("CORE_ITEM_DUPLICATE_CODE", duplicate.Code);
        var stockableService = await Assert.ThrowsAsync<ErpValidationException>(async () => await Send(await NewItem(ItemCode(), "Transport", type: 6)));
        Assert.Contains("isStockable", stockableService.Errors.Keys);
        var notPackaging = await Assert.ThrowsAsync<ErpException>(async () => await Send((await NewItem(ItemCode(), "Cu SGR greșit")) with { DepositItemId = first.Id }));
        Assert.Equal("CORE_INVALID_REFERENCE", notPackaging.Code);

        // Garantia SGR e un ambalaj; exceptia de UM: bax de 12 doar pentru acest articol.
        var deposit = await Send(await NewItem(ItemCode(), prefix + " Garanție SGR PET", type: 7));
        var lookups = await ItemLookups();
        var box = lookups.Units.Single(u => u.UneceCode == "XBX").Id;
        var water = await Send((await NewItem(ItemCode(), prefix + " Apă plată")) with
        {
            DepositItemId = deposit.Id, CnCode = "2201 10 11", NetWeightKg = "0.5", GrossWeightKg = "0.523",
            Uoms = [new UomLineDto(box, "12", false, true, false, false)],
        });
        var waterDetail = await Send(new GetItem(water.Id));
        Assert.Equal(("22011011", "0.523", "12"), (waterDetail.CnCode, waterDetail.GrossWeightKg, Assert.Single(waterDetail.Uoms).FactorToBase));

        var ean = NewEan13();
        var invalid = await Assert.ThrowsAsync<ErpValidationException>(() =>
            Send(new SaveItemBarcode(null, water.Id, ean[..12] + ((ean[12] - '0' + 1) % 10), 1, null, true, null)));
        Assert.Contains("barcode", invalid.Errors.Keys);
        await Send(new SaveItemBarcode(null, water.Id, ean, 1, box, true, null));
        var duplicateBarcode = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveItemBarcode(null, first.Id, ean, 1, null, true, null)));
        Assert.Equal("CORE_ITEM_DUPLICATE_BARCODE", duplicateBarcode.Code);

        Assert.Equal([water.Id], (await Send(new SearchItems(ean))).Items.Select(i => i.Id));
        Assert.Equal(3, (await Send(new SearchItems(prefix.ToLowerInvariant()))).Total);
        Assert.Equal([deposit.Id], (await Send(new SearchItems(prefix, ItemType: 7))).Items.Select(i => i.Id));

        var history = await Send(new GetItemHistory(water.Id));
        Assert.Equal(["Core.ItemBarcode", "Core.Item"], history.Select(h => h.EntityType));
    }

    [Fact]
    [Trait("Criteriu", "R314")]
    public async Task A_new_item_is_saved_together_with_its_barcode_or_not_at_all()
    {
        var ean = NewEan13();
        var code = ItemCode();
        var saved = await Send((await NewItem(code, "Articol cu cod de bare")) with { Barcode = $" {ean} " });
        var detail = await Send(new GetItem(saved.Id));
        var barcode = Assert.Single(detail.Barcodes);
        Assert.Equal((ean, (byte)1, null, true), (barcode.Barcode, barcode.BarcodeType, barcode.UomId, barcode.IsActive));
        Assert.Equal(["Core.Item", "Core.ItemBarcode"], (await Send(new GetItemHistory(saved.Id))).Select(h => h.EntityType).Order(StringComparer.Ordinal));

        // Codul luat, cu tipul dat de forma lui, opreste tot: articolul nu ramane fara codul cerut.
        var other = ItemCode();
        var taken = await Assert.ThrowsAsync<ErpException>(async () => await Send((await NewItem(other, "Al doilea")) with { Barcode = ean }));
        Assert.Equal("CORE_ITEM_DUPLICATE_BARCODE", taken.Code);
        Assert.Equal(0, (await Send(new SearchItems(other))).Total);

        var wrong = await Assert.ThrowsAsync<ErpValidationException>(async () =>
            await Send((await NewItem(other, "Cifra gresita")) with { Barcode = ean[..12] + ((ean[12] - '0' + 1) % 10) }));
        Assert.Contains("barcode", wrong.Errors.Keys);

        // La un articol existent codurile au lista lor.
        var existing = await Assert.ThrowsAsync<ErpValidationException>(async () =>
            await Send((await NewItem(code, "Redenumit")) with { Id = saved.Id, RowVersion = detail.RowVersion, Barcode = NewEan13() }));
        Assert.Contains("barcode", existing.Errors.Keys);
    }

    [Fact]
    [Trait("Criteriu", "02.01-N1.2")]
    public async Task A_barcode_belongs_to_a_variant_resolves_with_its_unit_factor_and_follows_a_merge()
    {
        var lookups = await ItemLookups();
        var box = lookups.Units.Single(u => u.UneceCode == "XBX").Id;
        var kept = await Send(await NewItem(ItemCode(), "Păstrat"));
        var removed = await Send((await NewItem(ItemCode(), "Unit")) with { Uoms = [new UomLineDto(box, "12", false, true, false, false)] });
        var ean = NewEan13();
        await Send(new SaveItemBarcode(null, removed.Id, ean, 1, box, true, null));

        // Fara varianta data, codul primeste varianta implicita a articolului; functia publica da articolul, varianta, UM si factorul.
        var defaultVariant = Assert.Single((await Send(new GetItemVariants(removed.Id))).Variants).Id;
        Assert.Equal(defaultVariant, Assert.Single((await Send(new GetItem(removed.Id))).Barcodes).VariantId);
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(database.ConnectionString);
        var resolved = await Dapper.SqlMapper.QuerySingleAsync<(int ItemId, int VariantId, int? UomId, decimal FactorToBase)>(connection,
            "SELECT ItemId, VariantId, UomId, FactorToBase FROM core.fn_ItemBarcode_Resolve(@ean);", new { ean });
        Assert.Equal((removed.Id, defaultVariant, (int?)box, 12m), resolved);

        // La unificare, codul trece pe varianta implicita a articolului pastrat.
        await Send(new MergeItems(kept.Id, removed.Id));
        var keptVariant = Assert.Single((await Send(new GetItemVariants(kept.Id))).Variants).Id;
        Assert.Equal((kept.Id, keptVariant), await Dapper.SqlMapper.QuerySingleAsync<(int, int)>(connection,
            "SELECT ItemId, VariantId FROM core.fn_ItemBarcode_Resolve(@ean);", new { ean }));
    }

    private static IReadOnlyList<string?> ItemRow(string? code, string name, string type = "Marfă", string set = "BUC", string vat = "S21",
        string? barcode = null, string? deposit = null, string? stockable = null) =>
        [code, name, type, stockable, set, vat, null, barcode, null, deposit, null, null, "0,5", null, null, null];

    private async Task<ImportJobDto> UploadItems(IEnumerable<IReadOnlyList<string?>> rows)
    {
        var content = Convert.ToBase64String(Sheet.Write(ItemSheet.Definition, [.. rows], []));
        var analysis = await Send(new AnalyzeItemImport("articole.xlsx", content));
        return await Send(new CreateItemImportJob(analysis));
    }

    private async Task<ImportJobDto> ConfirmItems(int jobId)
    {
        while (!(await Send(new ImportItemBatch(jobId))).Done)
        {
        }

        return await Send(new GetImportJob(jobId));
    }

    [Fact]
    public async Task Item_export_uses_the_import_columns_and_imports_update_by_code_with_barcodes()
    {
        var template = Sheet.Read(ItemSheet.Definition, (await Send(new GetItemImportTemplate())).Content);
        Assert.Equal("BAUT05", Assert.Single(template)["UomSet"]);

        var prefix = "W" + Guid.NewGuid().ToString("N")[..6];
        var existing = await Send(await NewItem(prefix + "-EX", prefix + " Existent"));
        var taken = NewEan13();
        await Send(new SaveItemBarcode(null, existing.Id, taken, 1, null, true, null));
        var ean = NewEan13();
        IReadOnlyList<string?>[] rows =
        [
            ItemRow(null, prefix + " Nou din serie", barcode: ean),                 // 2: valid, cod din serie, cod de bare nou
            ItemRow(prefix + "-EX", prefix + " Existent actualizat", set: "KG"),    // 3: actualizare dupa cod
            ItemRow(prefix + "-3", prefix + " Set greșit", set: "NUEXISTA"),        // 4: set necunoscut
            ItemRow(prefix + "-4", prefix + " EAN greșit", barcode: "5941234500012"), // 5: cifra de control
            ItemRow(prefix + "-5", prefix + " EAN luat", barcode: taken),           // 6: cod de bare al altui articol
            ItemRow(prefix + "-6", prefix + " Serviciu stocabil", type: "Serviciu", stockable: "Da"), // 7: validatorul fisei
            ItemRow(prefix + "-7", prefix + " Cu SGR", deposit: "NU-EXISTA"),       // 8: garantie SGR necunoscuta
        ];
        var job = await UploadItems(rows);
        Assert.Equal([4, 5, 6, 7, 8], job.Errors.Select(e => e.Row).Distinct());
        Assert.Contains(job.Warnings, w => w.Row == 3);

        var done = await ConfirmItems(job.Id);
        Assert.Equal((ImportStatus.Imported, 2), (done.Status, done.ImportedRows));
        var lookups = await ItemLookups();
        var updated = await Send(new GetItem(existing.Id));
        Assert.Equal((prefix + " Existent actualizat", lookups.UomSets.Single(x => x.Code == "KG").Id, "0.5"), (updated.Name, updated.UomSetId, updated.NetWeightKg));
        var created = Assert.Single((await Send(new SearchItems(ean))).Items);
        Assert.StartsWith("A-", created.Code, StringComparison.Ordinal);

        var export = await Send(new ExportItems(prefix));
        var exported = Sheet.Read(ItemSheet.Definition, export.Content);
        Assert.Equal(2, exported.Count);
        Assert.Contains(exported, r => r["Barcode"] == ean && r["UomSet"] == "BUC" && r["VatRate"] == "S21");

        var errors = Sheet.Read(ItemSheet.Definition, (await Send(new DownloadImportErrors(job.Id))).Content);
        Assert.Equal(5, errors.Count);
    }
}
