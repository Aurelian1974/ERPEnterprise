using Dapper;
using Erp.Core.Application.Items;
using Erp.Core.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Core.Tests.Sql;

/// <summary>Modelul articolelor cu variante configurabile (02.01, 3.3.1; A3): liste de valori cu grupe, atribute, familii cu axe si sabloane, model, variante pe sloturi, blocare.</summary>
public sealed partial class PartnerIntegrationTests
{
    private static string Tag() => Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    private async Task<(int ListId, Dictionary<string, int> Values)> NewList(string prefix, params string[] codes)
    {
        var list = await Send(new SaveValueList(null, "L" + Tag(), prefix, null, true, null));
        var values = new Dictionary<string, int>();
        var order = 1;
        foreach (var code in codes)
        {
            values[code] = (await Send(new SaveValueListValue(null, list.Id, null, code, code == "ROSU" ? "Roșu" : code, null, order++, true, null))).Id;
        }

        return (list.Id, values);
    }

    private async Task<int> NewAxis(string name, int listId) =>
        (await Send(new SaveItemAttributeDefinition(null, "A" + Tag(), name, 3, listId, null, null, 10, true, null))).Id;

    [Fact]
    [Trait("Criteriu", "02.01-3.3.1")]
    public async Task Value_list_groups_form_a_tree_of_at_most_three_levels_and_codes_are_unique()
    {
        var list = await Send(new SaveValueList(null, "L" + Tag(), "Culori", null, true, null));
        var listCode = (await Send(new GetValueList(list.Id))).List.Code;
        var duplicate = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveValueList(null, listCode.ToLowerInvariant(), "Dublura", null, true, null)));
        Assert.Equal("CORE_VALUE_LIST_DUPLICATE", duplicate.Code);

        var g1 = await Send(new SaveValueListGroup(null, list.Id, null, "G1", "Nivel 1", 1, true, null));
        var g2 = await Send(new SaveValueListGroup(null, list.Id, g1.Id, "G2", "Nivel 2", 1, true, null));
        var g3 = await Send(new SaveValueListGroup(null, list.Id, g2.Id, "G3", "Nivel 3", 1, true, null));
        var tooDeep = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveValueListGroup(null, list.Id, g3.Id, "G4", "Nivel 4", 1, true, null)));
        Assert.Equal("CORE_VALUE_GROUP_DEPTH", tooDeep.Code);
        var cycle = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveValueListGroup(g1.Id, list.Id, g3.Id, "G1", "Nivel 1", 1, true, g1.RowVersion)));
        Assert.Equal("CORE_VALUE_GROUP_DEPTH", cycle.Code);

        await using (var connection = new SqlConnection(database.ConnectionString))
        {
            // Inchiderea: grupa 3 are strabunii 3 (0), 2 (1), 1 (2).
            var ancestors = (await connection.QueryAsync<(int Ancestor, int Distance)>("SELECT AncestorGroupId, Distance FROM core.ValueListGroupAncestor WHERE GroupId = @Id ORDER BY Distance", new { g3.Id })).ToList();
            Assert.Equal([(g3.Id, 0), (g2.Id, 1), (g1.Id, 2)], ancestors);
        }

        // Mutarea subarborelui sub o radacina noua reface inchiderea si nu depaseste 3 niveluri.
        var other = await Send(new SaveValueListGroup(null, list.Id, null, "R2", "Alta radacina", 2, true, null));
        var moved = await Send(new SaveValueListGroup(g2.Id, list.Id, other.Id, "G2", "Nivel 2", 1, true, g2.RowVersion));
        Assert.NotNull(moved.RowVersion);
        await using (var connection = new SqlConnection(database.ConnectionString))
        {
            var ancestors = (await connection.QueryAsync<(int Ancestor, int Distance)>("SELECT AncestorGroupId, Distance FROM core.ValueListGroupAncestor WHERE GroupId = @Id ORDER BY Distance", new { g3.Id })).ToList();
            Assert.Equal([(g3.Id, 0), (g2.Id, 1), (other.Id, 2)], ancestors);
        }

        var value = await Send(new SaveValueListValue(null, list.Id, g3.Id, "ROSU", "Roșu", "#ff0000", 1, true, null));
        var sameCode = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveValueListValue(null, list.Id, null, "rosu", "Alt roșu", null, 2, true, null)));
        Assert.Equal("CORE_VALUE_LIST_DUPLICATE", sameCode.Code);
        var detail = await Send(new GetValueList(list.Id));
        Assert.Equal("#FF0000", detail.Values.Single(v => v.Id == value.Id).ColorHex);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.3.1")]
    public async Task Variants_follow_the_family_axes_templates_allowed_values_and_lock_after_first_use()
    {
        var (sizeList, sizes) = await NewList("Mărimi", "S", "M", "L");
        var (colorList, colors) = await NewList("Culori", "ROSU", "ALB");
        var sizeAxis = await NewAxis("Mărime", sizeList);
        var colorAxis = await NewAxis("Culoare", colorList);
        var material = (await Send(new SaveItemAttributeDefinition(null, "T" + Tag(), "Material", 2, null, null, null, 30, true, null))).Id;

        var tag = Tag();
        var family = await Send(new SaveItemFamily(null, "FAM" + tag, "Tricouri", null, true, null, colorAxis, sizeAxis, null, 1, false, "{ITEM} {AX2} {AX1} {MAT}", "{ITEM}-{AX1}-{AX2}",
            [new FamilyAttributeInput(material, 10, true, "MAT")], [new FamilyStockLevelInput(1, 1, 2, null)], [new SlotValueInput(1, colors["ROSU"])]));
        var badTemplate = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveItemFamily(null, "FAM" + Tag(), "Rău", null, true, null, colorAxis, null, null, 1, false, "{ITEM} {NECUNOSCUT}", null)));
        Assert.Equal("CORE_ITEM_TEMPLATE_INVALID", badTemplate.Code);
        var sameAxis = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveItemFamily(null, "FAM" + Tag(), "Dublu", null, true, null, colorAxis, colorAxis, null)));
        Assert.Equal("CORE_INVALID_REFERENCE", sameAxis.Code);
        var detail = await Send(new GetItemFamily(family.Id));
        Assert.Equal((colorAxis, sizeAxis, (byte)1), (detail.Axis1AttributeId, detail.Axis2AttributeId, detail.VariantCreationMode));
        Assert.Single(detail.Attributes);
        Assert.Equal([new SlotValueInput(1, colors["ROSU"])], detail.Defaults);

        var item = await Send((await NewItem(ItemCode(), "Tricou Basic")));
        await SetFamily(item.Id, family.Id);

        // Atributul obligatoriu lipseste, apoi modelul se salveaza; paleta familiei da culorile implicite.
        var required = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveItemModel(item.Id, [], [], true)));
        Assert.Equal("CORE_ITEM_ATTRIBUTE_REQUIRED", required.Code);
        await Send(new SaveItemModel(item.Id, [new ItemAttributeValueInput(material, null, "Bumbac", null, null)], [new SlotValueInput(2, sizes["S"]), new SlotValueInput(2, sizes["M"])], true));
        var model = await Send(new GetItemModel(item.Id));
        Assert.Equal(2, model.Slots.Count);
        Assert.Equal([new SlotValueInput(1, colors["ROSU"]), new SlotValueInput(2, sizes["S"]), new SlotValueInput(2, sizes["M"])], model.Allowed.OrderBy(a => a.Slot).ThenBy(a => a.ValueId));
        var foreign = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveItemModel(item.Id, [new ItemAttributeValueInput(material, null, "Bumbac", null, null)], [new SlotValueInput(2, colors["ALB"])])));
        Assert.Equal("CORE_INVALID_REFERENCE", foreign.Code);

        // La prima utilizare varianta se creeaza pe loc, cu SKU si denumire din sabloane; aceeasi combinatie intoarce aceeasi varianta.
        var itemCode = (await Send(new GetItem(item.Id))).Code;
        var ensured = await Ensure(item.Id, colors["ROSU"], sizes["M"], null);
        Assert.True(ensured.Created);
        Assert.False((await Ensure(item.Id, colors["ROSU"], sizes["M"], null)).Created);
        var variants = await Send(new GetItemVariants(item.Id));
        var created = variants.Variants.Single(v => v.Id == ensured.VariantId);
        Assert.Equal($"{itemCode}-ROSU-M", created.Code);
        Assert.Equal("Tricou Basic M Roșu Bumbac", created.Name);
        Assert.DoesNotContain(variants.Variants, v => v.Axis1ValueId is null);   // varianta implicita nefolosita a facut loc
        // Serviciul intoarce eroarea SQL bruta (maparea in coduri stabile o face conducta comenzilor).
        var notAllowed = await Assert.ThrowsAsync<SqlException>(() => Ensure(item.Id, colors["ALB"], sizes["M"], null));
        Assert.Equal(50083, notAllowed.Number);
        var missingSlot = await Assert.ThrowsAsync<SqlException>(() => Ensure(item.Id, colors["ROSU"], null, null));
        Assert.Equal(50083, missingSlot.Number);

        // Generarea creeaza combinatiile lipsa (rosu x S).
        Assert.Equal(1, await Send(new GenerateItemVariants(item.Id)));
        Assert.Equal(0, await Send(new GenerateItemVariants(item.Id)));

        // Codul de bare identifica varianta (N1.2): articolul cu axe cere varianta, iar codul se rezolva la ea.
        var ean = NewEan13();
        var noVariant = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveItemBarcode(null, item.Id, ean, 1, null, true, null)));
        Assert.Equal("CORE_INVALID_REFERENCE", noVariant.Code);
        await Send(new SaveItemBarcode(null, item.Id, ean, 1, null, true, null, ensured.VariantId));
        await using (var connection = new SqlConnection(database.ConnectionString))
            Assert.Equal(ensured.VariantId, await connection.ExecuteScalarAsync<int>("SELECT VariantId FROM core.fn_ItemBarcode_Resolve(@ean);", new { ean }));

        // Dupa prima utilizare: SKU-ul, atributele, UM si axele familiei se blocheaza; valorile folosite raman permise.
        await MarkUsed(ensured.VariantId);
        var current = (await Send(new GetItemVariants(item.Id))).Variants.Single(v => v.Id == ensured.VariantId);
        var skuLocked = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveItemVariant(current.Id, item.Id, "ALT-SKU", current.Name, true, current.RowVersion)));
        Assert.Equal("CORE_ITEM_MODEL_LOCKED", skuLocked.Code);
        var attributesLocked = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveItemModel(item.Id, [new ItemAttributeValueInput(material, null, "Poliester", null, null)],
            [new SlotValueInput(1, colors["ROSU"]), new SlotValueInput(2, sizes["M"])])));
        Assert.Equal("CORE_ITEM_MODEL_LOCKED", attributesLocked.Code);
        var inUse = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveItemModel(item.Id, [new ItemAttributeValueInput(material, null, "Bumbac", null, null)], [new SlotValueInput(1, colors["ROSU"])])));
        Assert.Equal("CORE_ITEM_ALLOWED_VALUE_IN_USE", inUse.Code);
        var lockedFamily = (await Send(new GetItemFamily(family.Id)));
        Assert.NotNull(lockedFamily.LockedAt);
        var axesLocked = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveItemFamily(family.Id, "FAM" + tag, "Tricouri", null, true, lockedFamily.RowVersion, sizeAxis, colorAxis, null, 1, false,
            lockedFamily.NameTemplate, lockedFamily.SkuTemplate, lockedFamily.Attributes, [], [])));
        Assert.Equal("CORE_ITEM_FAMILY_LOCKED", axesLocked.Code);
        var moveFamily = await Assert.ThrowsAsync<ErpException>(() => SetFamily(item.Id, null));
        Assert.Equal("CORE_ITEM_FAMILY_CHANGE_BLOCKED", moveFamily.Code);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.3.1")]
    public async Task In_immediate_mode_saving_the_model_creates_every_combination_and_the_group_palette_feeds_the_defaults()
    {
        var (sizeList, sizes) = await NewList("Mărimi", "S", "M", "L");
        var (colorList, colors) = await NewList("Culori", "ROSU", "ALB");
        var sizeAxis = await NewAxis("Mărime", sizeList);
        var colorAxis = await NewAxis("Culoare", colorList);
        var family = await Send(new SaveItemFamily(null, "FAM" + Tag(), "Pantofi", null, true, null, sizeAxis, colorAxis, null, 2, false, null, null, null, null, [new SlotValueInput(1, sizes["L"])]));

        var group = await Send(new SaveItemGroup(null, "GR" + Tag(), "Încălțăminte", null, 10, true, null));
        Assert.Equal(2, await Send(new SaveItemGroupPalette(group.Id, [colors["ROSU"], colors["ALB"]])));
        Assert.Equal(2, (await Send(new GetItemGroupPalette(group.Id))).Count);

        var item = await Send((await NewItem(ItemCode(), "Pantof")) with { ItemGroupId = group.Id });
        await SetFamily(item.Id, family.Id);
        await Send(new SaveItemModel(item.Id, [], [], true));
        var model = await Send(new GetItemModel(item.Id));
        // Slot 1 (marimi) din valorile implicite ale familiei, slot 2 (culori) din paleta grupei.
        Assert.Equal([new SlotValueInput(1, sizes["L"]), new SlotValueInput(2, colors["ROSU"]), new SlotValueInput(2, colors["ALB"])],
            model.Allowed.OrderBy(a => a.Slot).ThenBy(a => a.ValueId).ToList().OrderBy(a => a.Slot).ThenBy(a => a.ValueId == colors["ROSU"] ? 0 : 1));
        var variants = (await Send(new GetItemVariants(item.Id))).Variants;
        Assert.Equal(2, variants.Count);   // modul imediat: o varianta pentru fiecare combinatie permisa
        Assert.All(variants, v => Assert.Equal(sizes["L"], v.Axis1ValueId));
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.3.1")]
    [Trait("Regula", "SP-27")]
    public async Task A_default_variant_still_referenced_stays_and_new_variants_are_created_inside_the_callers_transaction()
    {
        var (sizeList, sizes) = await NewList("Mărimi", "S", "M");
        var sizeAxis = await NewAxis("Mărime", sizeList);
        var family = await Send(new SaveItemFamily(null, "FAM" + Tag(), "Șepci", null, true, null, sizeAxis, null, null, 1, false, null, null));

        // Varianta implicita primeste un cod de bare inainte ca articolul sa aiba axe: nefolosita (FirstUsedAt NULL), dar referita.
        var item = await Send(await NewItem(ItemCode(), "Șapcă"));
        await Send(new SaveItemBarcode(null, item.Id, NewEan13(), 1, null, true, null));
        await SetFamily(item.Id, family.Id);
        await Send(new SaveItemModel(item.Id, [], [new SlotValueInput(1, sizes["S"]), new SlotValueInput(1, sizes["M"])], true));

        // In tranzactia apelantului (ca in conducta comenzilor): varianta implicita nu poate fi stearsa, iar varianta noua se creeaza totusi.
        var ensured = await InTransaction<IItemVariantService, EnsuredVariant>(service => service.EnsureAsync(item.Id, sizes["S"], null, null, Ct));
        Assert.True(ensured.Created);
        Assert.Equal(1, await Send(new GenerateItemVariants(item.Id)));

        var variants = (await Send(new GetItemVariants(item.Id))).Variants;
        Assert.Equal(3, variants.Count);
        Assert.Contains(variants, v => v.Axis1ValueId is null);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.3.1")]
    public async Task A_palette_keeps_a_value_deactivated_meanwhile_but_refuses_a_new_inactive_one_and_the_defaults_skip_it()
    {
        var (listId, colors) = await NewList("Culori", "ROSU", "ALB", "NEGRU", "VERDE");
        var colorAxis = await NewAxis("Culoare", listId);
        var familyCode = "FAM" + Tag();
        var family = await Send(new SaveItemFamily(null, familyCode, "Mănuși", null, true, null, colorAxis, null, null, 1, false, null, null, [], [],
            [new SlotValueInput(1, colors["NEGRU"]), new SlotValueInput(1, colors["VERDE"])]));
        var otherCode = "FAM" + Tag();
        var other = await Send(new SaveItemFamily(null, otherCode, "Mănuși", null, true, null, colorAxis, null, null, 1, false, null, null, [], [], [new SlotValueInput(1, colors["NEGRU"])]));
        var group = await Send(new SaveItemGroup(null, "GR" + Tag(), "Accesorii", null, 10, true, null));
        await Send(new SaveItemGroupPalette(group.Id, [colors["ROSU"]]));
        foreach (var value in (await Send(new GetValueList(listId))).Values.Where(v => v.Code is "ROSU" or "NEGRU"))
        {
            await Send(new SaveValueListValue(value.Id, listId, null, value.Code, value.Name, null, value.SortOrder, false, value.RowVersion));
        }

        // Rosu era in paleta: ramane, iar paleta se poate salva. Negru nu era, deci nu mai intra.
        Assert.Equal(2, await Send(new SaveItemGroupPalette(group.Id, [colors["ROSU"], colors["ALB"]])));
        var refused = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveItemGroupPalette(group.Id, [colors["ROSU"], colors["ALB"], colors["NEGRU"]])));
        Assert.Equal("CORE_INVALID_REFERENCE", refused.Code);

        // La fel la valorile implicite ale familiei: Negru era intre ele, Rosu nu.
        SaveItemFamily Defaults(ItemFamilySaved from, params string[] codes) => new(from.Id, from.Id == other.Id ? otherCode : familyCode, "Mănuși", null, true, from.RowVersion, colorAxis, null, null, 1, false,
            null, null, [], [], [.. codes.Select(c => new SlotValueInput(1, colors[c]))]);
        var kept = await Send(Defaults(family, "NEGRU", "VERDE", "ALB"));
        var refusedDefault = await Assert.ThrowsAsync<ErpException>(() => Send(Defaults(kept, "NEGRU", "VERDE", "ROSU")));
        Assert.Equal("CORE_INVALID_REFERENCE", refusedDefault.Code);
        family = await Send(Defaults(kept, "NEGRU", "VERDE"));

        // Pe o versiune depasita se spune ca familia s-a schimbat, nu ca valoarea scoasa intre timp de un coleg ar fi nou pusa.
        var withoutBlack = await Send(Defaults(other, "VERDE"));
        Assert.Equal("CORE_ITEM_FAMILY_STALE", (await Assert.ThrowsAsync<ErpException>(() => Send(Defaults(other, "NEGRU", "VERDE")))).Code);
        Assert.Equal("CORE_INVALID_REFERENCE", (await Assert.ThrowsAsync<ErpException>(() => Send(Defaults(withoutBlack, "NEGRU", "VERDE")))).Code);

        // Modelul nou primeste numai valorile active: din paleta grupei lui, din cea a grupei parinte, iar fara grupa din cea a familiei. Grupa care are in
        // paleta numai valori dezactivate conteaza ca una fara paleta.
        var child = await Send(new SaveItemGroup(null, "GR" + Tag(), "Mănuși de iarnă", group.Id, 10, true, null));
        var inactiveOnly = await Send(new SaveItemGroup(null, "GR" + Tag(), "Mănuși de vară", group.Id, 20, true, null));
        await Send(new SaveItemGroupPalette(inactiveOnly.Id, [colors["VERDE"]]));
        var green = (await Send(new GetValueList(listId))).Values.Single(v => v.Code == "VERDE");
        var off = await Send(new SaveValueListValue(green.Id, listId, null, green.Code, green.Name, null, green.SortOrder, false, green.RowVersion));
        Assert.Equal("ALB", await ProposedAndSaved(inactiveOnly.Id));
        await Send(new SaveValueListValue(green.Id, listId, null, green.Code, green.Name, null, green.SortOrder, true, off.RowVersion));
        Assert.Equal(["ALB", "ALB", "VERDE"], [await ProposedAndSaved(group.Id), await ProposedAndSaved(child.Id), await ProposedAndSaved(null)]);

        // Propunerea din ecran si salvarea cu valorile implicite dau aceeasi paleta.
        async Task<string> ProposedAndSaved(int? groupId)
        {
            var item = await Send((await NewItem(ItemCode(), "Mănușă")) with { ItemGroupId = groupId });
            await SetFamily(item.Id, family.Id);
            var proposed = (await Send(new GetItemModel(item.Id))).Palette;
            await Send(new SaveItemModel(item.Id, [], [], true));
            Assert.Equal(proposed, (await Send(new GetItemModel(item.Id))).Allowed);
            return string.Join(',', proposed.Select(p => colors.Single(c => c.Value == p.ValueId).Key));
        }
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.3.1")]
    public async Task The_document_grid_offers_only_the_models_whose_family_has_axes()
    {
        var (sizeList, _) = await NewList("Mărimi", "S");
        var tag = Tag();
        var withAxes = await Send(new SaveItemFamily(null, "FX" + tag, "Cu axe", null, true, null, await NewAxis("Mărime", sizeList), null, null));
        var plain = await Send(new SaveItemFamily(null, "FP" + tag, "Fără axe", null, true, null));
        var name = "Model " + tag;
        async Task<int> Item(string suffix, int? familyId)
        {
            var item = await Send(await NewItem(ItemCode(), $"{name} {suffix}"));
            if (familyId is { } id)
            {
                await SetFamily(item.Id, id);
            }

            return item.Id;
        }

        var (model, noAxes, noFamily) = (await Item("A", withAxes.Id), await Item("B", plain.Id), await Item("C", null));
        async Task<int[]> Found(bool? hasAxes) => [.. (await Send(new SearchItems(name, HasAxes: hasAxes))).Items.Select(i => i.Id)];
        Assert.Equal([model], await Found(true));
        Assert.Equal([noAxes, noFamily], await Found(false));
        Assert.Equal([model, noAxes, noFamily], await Found(null));
    }

    /// <summary>Varianta ceruta din grila unui document (Core.Item.View) se creeaza inaintea lui, deci are urma ei in audit.</summary>
    [Fact]
    [Trait("Criteriu", "02.01-3.3.1")]
    [Trait("Regula", "NET-04")]
    public async Task A_variant_created_from_the_document_grid_leaves_its_own_audit_entry()
    {
        var (sizeList, sizes) = await NewList("Mărimi", "S");
        var family = await Send(new SaveItemFamily(null, "FAM" + Tag(), "Tricouri", null, true, null, await NewAxis("Mărime", sizeList), null, null, 1, false, null, null));
        var item = await Send(await NewItem(ItemCode(), "Tricou"));
        await SetFamily(item.Id, family.Id);
        await Send(new SaveItemModel(item.Id, [], [new SlotValueInput(1, sizes["S"])], false));

        var ensured = await Send(new EnsureItemVariant(item.Id, sizes["S"], null, null));
        Assert.True(ensured.Created);
        await using var connection = new SqlConnection(database.ConnectionString);
        var audit = Assert.Single(await connection.QueryAsync<string>(
            "SELECT Changes FROM core.AuditEntry WHERE Action = N'Core.ItemVariant.Ensure' AND EntityType = N'Core.ItemVariant' AND EntityId = @VariantId;",
            new { ensured.VariantId }));
        Assert.Contains($"\"itemId\":{item.Id},", audit, StringComparison.Ordinal);
        Assert.Contains("\"created\":true", audit, StringComparison.Ordinal);
    }

    private Task<T> InTransaction<TService, T>(Func<TService, Task<T>> action) where TService : notnull => Use(action);

    private Task<EnsuredVariant> Ensure(int itemId, int? v1, int? v2, int? v3) =>
        Use<IItemVariantService, EnsuredVariant>(service => service.EnsureAsync(itemId, v1, v2, v3, Ct));

    private Task<bool> MarkUsed(int variantId) =>
        Use<IItemVariantService, bool>(async service =>
        {
            await service.MarkUsedAsync(variantId, Ct);
            return true;
        });
}
