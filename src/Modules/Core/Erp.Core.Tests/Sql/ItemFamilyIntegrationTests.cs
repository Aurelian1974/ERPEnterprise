using Dapper;
using Erp.Core.Application;
using Erp.Core.Application.Items;
using Erp.Core.Application.Organization;
using Erp.Core.Contracts;
using Microsoft.Data.SqlClient;

namespace Erp.Core.Tests.Sql;

/// <summary>Familiile de articole (02.01, 3.3.1; A3): codul NC8 al familiei mostenit de articole (A6 3.6) si tara de origine a articolului.</summary>
public sealed partial class PartnerIntegrationTests
{
    private async Task<(string? Cn, bool Overridden)> ItemCn(int itemId)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        return await connection.QuerySingleAsync<(string?, bool)>("SELECT CnCode, CnCodeOverridden FROM core.Item WHERE Id = @itemId", new { itemId });
    }

    private async Task<ItemFamilyChanged> SetFamily(int itemId, int? familyId, bool resetCnCode = false) =>
        await Send(new SetItemFamily(itemId, familyId, (await Send(new GetItem(itemId))).RowVersion, resetCnCode));

    [Fact]
    [Trait("Criteriu", "02.01-3.3.1")]
    public async Task A_family_cn_code_is_inherited_by_its_items_until_one_gets_its_own()
    {
        var code = "F" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var family = await Send(new SaveItemFamily(null, code, "Apă", "22011011", true, null));
        var duplicate = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveItemFamily(null, code.ToLowerInvariant(), "Alta", null, true, null)));
        Assert.Equal("CORE_ITEM_FAMILY_DUPLICATE", duplicate.Code);
        var unknownCn = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveItemFamily(null, code + "X", "Alta", "99999999", true, null)));
        Assert.Equal("CORE_CN_CODE_INVALID", unknownCn.Code);

        // Intra in familie: fara cod propriu preia codul familiei; cu alt cod il pastreaza ca propriu.
        var follower = (await Send(await NewItem(ItemCode(), "Urmăritor"))).Id;
        var own = (await Send(await NewItem(ItemCode(), "Propriu") with { CnCode = "22021000" })).Id;
        await SetFamily(follower, family.Id);
        await SetFamily(own, family.Id);
        Assert.Equal(("22011011", false), await ItemCn(follower));
        Assert.Equal(("22021000", true), await ItemCn(own));

        // Schimbarea codului familiei: ecranul arata cat se schimba, apoi doar articolele fara cod propriu il preiau.
        Assert.Equal(new ItemFamilyCnPreviewDto(1, 1), await Send(new PreviewItemFamilyCnCode(family.Id, "22011019")));
        var changed = await Send(new SaveItemFamily(family.Id, code, "Apă", "22011019", true, family.RowVersion));
        Assert.Equal(1, changed.UpdatedItems);
        Assert.Equal(("22011019", false), await ItemCn(follower));
        Assert.Equal(("22021000", true), await ItemCn(own));

        // CodNcArticolModificat (N5.2): codul din fisa e sursa Item; intrarea in familie si codul familiei, sursa Family.
        Assert.Equal([(null, null, "22011011", "Family"), (null, "22011011", "22011019", "Family")], await CnEvents(follower));
        Assert.Equal([(null, null, "22021000", "Item")], await CnEvents(own));
        var listed = (await Send(new ListItemFamilies())).Single(f => f.Id == family.Id);
        Assert.Equal((2, 1), (listed.ActiveItems, listed.FollowingItems));

        // „Revino la codul familiei”; un cod pus de mana in fisa articolului il face din nou propriu.
        // Familia se schimba numai pe versiunea citita: altfel modificarea facuta intre timp de altcineva ar trece drept a celui de aici.
        var read = await Send(new GetItem(own));
        var reset = await SetFamily(own, family.Id, resetCnCode: true);
        // Raspunsul are familia si codul NC8 de dupa schimbare, cu versiunea noua: ecranul le preia si fara recitire.
        var after = await Send(new GetItem(own));
        Assert.Equal((after.ItemFamilyId, after.ItemFamilyName, after.ItemFamilyCnCode, after.CnCode, after.CnCodeOverridden),
            (reset.ItemFamilyId, reset.ItemFamilyName, reset.ItemFamilyCnCode, reset.CnCode, reset.CnCodeOverridden));
        Assert.Equal(("22011019", false), (reset.CnCode, reset.CnCodeOverridden));
        Assert.Equal(after.RowVersion, reset.RowVersion);
        Assert.Equal(CoreErrorCodes.ConcurrencyConflict, (await Assert.ThrowsAsync<ErpException>(() => Send(new SetItemFamily(own, null, read.RowVersion)))).Code);
        await Assert.ThrowsAsync<ErpValidationException>(() => Send(new SetItemFamily(own, null, null)));
        Assert.Equal(("22011019", false), await ItemCn(own));
        var detail = await Send(new GetItem(follower));
        await Send(await NewItem(null, "x") with { Id = follower, Code = detail.Code, Name = detail.Name, UomSetId = detail.UomSetId, DefaultVatRateId = detail.DefaultVatRateId,
            CnCode = "22021000", RowVersion = detail.RowVersion });
        Assert.Equal(("22021000", true), await ItemCn(follower));
        Assert.Equal(("Apă", "22011019"), ((await Send(new GetItem(follower))).ItemFamilyName, (await Send(new GetItem(follower))).ItemFamilyCnCode));

        // Familia stale si familia cu articole active nu se dezactiveaza.
        var stale = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveItemFamily(family.Id, code, "Apă", "22011019", true, family.RowVersion)));
        Assert.Equal("CORE_ITEM_FAMILY_STALE", stale.Code);
        var current = (await Send(new ListItemFamilies())).Single(f => f.Id == family.Id);
        var inUse = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveItemFamily(family.Id, code, "Apă", "22011019", false, current.RowVersion)));
        Assert.Equal("CORE_ITEM_FAMILY_HAS_ITEMS", inUse.Code);
    }

    /// <summary>
    /// Axa si atributul pe care un coleg le-a scos din familie si le-a dezactivat: o salvare pornita de la versiunea dinainte afla ca familia s-a schimbat, nu
    /// ca ele nu sunt active. Pe versiunea de acum, raman refuzate ca nou puse.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.01-3.3.1")]
    public async Task A_stale_family_is_reported_before_the_axes_and_attributes_removed_meanwhile()
    {
        var (listId, _) = await NewList("Culori", "ROSU");
        SaveItemAttributeDefinition Axis(int? id, string code, bool active, byte[]? version) => new(id, code, "Culoare", 3, listId, null, null, 10, active, version);
        SaveItemAttributeDefinition Text(int? id, string code, bool active, byte[]? version) => new(id, code, "Material", 2, null, null, null, 20, active, version);
        var (axisCode, textCode, familyCode) = ("A" + Tag(), "T" + Tag(), "FAM" + Tag());
        var (axis, text) = (await Send(Axis(null, axisCode, true, null)), await Send(Text(null, textCode, true, null)));
        SaveItemFamily Family(int? id, byte[]? version, bool withAxis, bool withText) => new(id, familyCode, "Eșarfe", null, true, version, withAxis ? axis.Id : null, null, null, 1,
            false, null, null, withText ? [new FamilyAttributeInput(text.Id, 10, false, "MAT")] : [], [], []);
        var read = await Send(Family(null, null, true, true));

        var changed = await Send(Family(read.Id, read.RowVersion, false, false));
        await Send(Axis(axis.Id, axisCode, false, axis.RowVersion));
        await Send(Text(text.Id, textCode, false, text.RowVersion));

        async Task<string> Refused(byte[]? version, bool withAxis, bool withText) =>
            (await Assert.ThrowsAsync<ErpException>(() => Send(Family(read.Id, version, withAxis, withText)))).Code;
        Assert.Equal(["CORE_ITEM_FAMILY_STALE", "CORE_ITEM_FAMILY_STALE"], [await Refused(read.RowVersion, true, false), await Refused(read.RowVersion, false, true)]);
        Assert.Equal(["CORE_INVALID_REFERENCE", "CORE_INVALID_REFERENCE"], [await Refused(changed.RowVersion, true, false), await Refused(changed.RowVersion, false, true)]);
        Assert.Equal("CORE_ITEM_FAMILY_NOT_FOUND", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(Family(int.MaxValue, changed.RowVersion, false, false) with { Code = "FAM" + Tag() }))).Code);
    }

    /// <summary>Evenimentele CodNcArticolModificat ale unui articol (N5.2), in ordine: (varianta, vechi, nou, sursa).</summary>
    private async Task<List<(int? Variant, string? Old, string? New, string Source)>> CnEvents(int itemId)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        return [.. await connection.QueryAsync<(int?, string?, string?, string)>("""
            SELECT CAST(JSON_VALUE(Payload, '$.itemVariantId') AS int), JSON_VALUE(Payload, '$.oldCnCode'), JSON_VALUE(Payload, '$.newCnCode'),
                   JSON_VALUE(Payload, '$.source')
            FROM core.Outbox
            WHERE EventType = N'Erp.Core.Contracts.CodNcArticolModificat' AND JSON_VALUE(Payload, '$.itemId') = CAST(@itemId AS nvarchar(20))
            ORDER BY Id;
            """, new { itemId })];
    }

    private async Task<(int Count, int? FamilyId)> ItemChangedEvents(int itemId)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        var payloads = (await connection.QueryAsync<string>("""
            SELECT Payload FROM core.Outbox
            WHERE EventType = N'Erp.Core.Contracts.ArticolModificat' AND JSON_VALUE(Payload, '$.itemId') = CAST(@itemId AS nvarchar(20))
            ORDER BY Id;
            """, new { itemId })).ToList();
        using var last = System.Text.Json.JsonDocument.Parse(payloads[^1]);
        var family = last.RootElement.GetProperty("itemFamilyId");
        return (payloads.Count, family.ValueKind == System.Text.Json.JsonValueKind.Null ? null : family.GetInt32());
    }

    [Fact]
    public async Task Item_changed_is_published_with_the_family_when_the_item_is_saved_moved_to_a_family_or_its_model_is_saved()
    {
        var family = await Send(new SaveItemFamily(null, "F" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), "Familie eveniment", null, true, null));
        var item = (await Send(await NewItem(ItemCode(), "Cu eveniment"))).Id;
        Assert.Equal((1, (int?)null), await ItemChangedEvents(item));

        await SetFamily(item, family.Id);
        Assert.Equal((2, (int?)family.Id), await ItemChangedEvents(item));

        await Send(new SaveItemModel(item, [], []));
        Assert.Equal((3, (int?)family.Id), await ItemChangedEvents(item));

        await SetFamily(item, null);
        Assert.Equal((4, (int?)null), await ItemChangedEvents(item));
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.3.1")]
    public async Task The_country_of_origin_is_saved_on_the_item_and_needs_the_current_version()
    {
        var item = (await Send(await NewItem(ItemCode(), "Cu origine"))).Id;
        Assert.Null((await Send(new GetItem(item))).CountryOfOriginCode);

        var first = await Send(new SaveItemTradeInfo(item, "cn", null));
        var detail = await Send(new GetItem(item));
        Assert.Equal("CN", detail.CountryOfOriginCode);
        Assert.NotNull(detail.TradeInfoRowVersion);

        var stale = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveItemTradeInfo(item, "TR", null)));
        Assert.Equal("CORE_ITEM_TRADE_INFO_STALE", stale.Code);
        var invalid = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveItemTradeInfo(item, "ZZ", first.RowVersion)));
        Assert.Equal("CORE_INVALID_REFERENCE", invalid.Code);
        await Send(new SaveItemTradeInfo(item, null, first.RowVersion));
        Assert.Null((await Send(new GetItem(item))).CountryOfOriginCode);

        var denied = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveItemFamily(null, "F" + Guid.NewGuid().ToString("N")[..8], "Fără drept", null, true, null),
            without: CorePermissions.ItemFamilyManage));
        Assert.Equal(ErpErrorKind.Forbidden, denied.Kind);
    }
}
