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
        await Send(new SetItemFamily(item.Id, family.Id));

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
        var moveFamily = await Assert.ThrowsAsync<ErpException>(() => Send(new SetItemFamily(item.Id, null)));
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
        await Send(new SetItemFamily(item.Id, family.Id));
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
        await Send(new SetItemFamily(item.Id, family.Id));
        await Send(new SaveItemModel(item.Id, [], [new SlotValueInput(1, sizes["S"]), new SlotValueInput(1, sizes["M"])], true));

        // In tranzactia apelantului (ca in conducta comenzilor): varianta implicita nu poate fi stearsa, iar varianta noua se creeaza totusi.
        var ensured = await InTransaction<IItemVariantService, EnsuredVariant>(service => service.EnsureAsync(item.Id, sizes["S"], null, null, Ct));
        Assert.True(ensured.Created);
        Assert.Equal(1, await Send(new GenerateItemVariants(item.Id)));

        var variants = (await Send(new GetItemVariants(item.Id))).Variants;
        Assert.Equal(3, variants.Count);
        Assert.Contains(variants, v => v.Axis1ValueId is null);
    }

    private async Task<T> InTransaction<TService, T>(Func<TService, Task<T>> action) where TService : notnull
    {
        using var provider = Services(null, []);
        await using var scope = provider.CreateAsyncScope();
        var unit = scope.ServiceProvider.GetRequiredService<Erp.Core.Application.Abstractions.IUnitOfWork>();
        await unit.BeginAsync(Ct);
        var result = await action(scope.ServiceProvider.GetRequiredService<TService>());
        await unit.CommitAsync(Ct);
        return result;
    }

    private Task<EnsuredVariant> Ensure(int itemId, int? v1, int? v2, int? v3) =>
        Use<IItemVariantService, EnsuredVariant>(service => service.EnsureAsync(itemId, v1, v2, v3, Ct));

    private Task<bool> MarkUsed(int variantId) =>
        Use<IItemVariantService, bool>(async service =>
        {
            await service.MarkUsedAsync(variantId, Ct);
            return true;
        });
}
