using System.Data;
using Dapper;
using Erp.Core.Application.Items;
using Erp.Core.Application.Organization;
using Erp.Core.Contracts;

namespace Erp.Core.Infrastructure.Items;

/// <summary>Familiile de articole si datele de comert exterior ale articolului prin core.usp_ItemFamily*, core.usp_Item_SetFamily si core.usp_ItemTradeInfo_Save (A3).</summary>
public sealed class ItemFamilyStore(IDbSession session) : IItemFamilyStore
{
    public async Task<IReadOnlyList<ItemFamilyDto>> ListAsync(CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<ItemFamilyDto>(Command("core.usp_ItemFamily_List", null, ct)).ConfigureAwait(false)];

    public async Task<ItemFamilyDetailDto> GetAsync(int id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("core.usp_ItemFamily_Get", new { Id = id }, ct)).ConfigureAwait(false);
        var head = await grid.ReadSingleAsync<FamilyHead>().ConfigureAwait(false);
        var attributes = (await grid.ReadAsync<FamilyAttributeInput>().ConfigureAwait(false)).ToList();
        var levels = (await grid.ReadAsync<FamilyStockLevelInput>().ConfigureAwait(false)).ToList();
        var defaults = (await grid.ReadAsync<SlotValueInput>().ConfigureAwait(false)).ToList();
        return new ItemFamilyDetailDto(head.Id, head.Code, head.Name, head.CnCode, head.IsActive, head.RowVersion, head.Axis1AttributeId, head.Axis2AttributeId, head.Axis3AttributeId,
            head.VariantCreationMode, head.CollapseSingleGroup, head.NameTemplate, head.SkuTemplate, head.LockedAt, head.ActiveItems, head.FollowingItems, attributes, levels, defaults);
    }

    public Task<ItemFamilySaved> SaveAsync(SaveItemFamily command, int userId, CancellationToken ct)
    {
        var attributes = new DataTable();
        attributes.Columns.Add("AttributeId", typeof(int));
        attributes.Columns.Add("SortOrder", typeof(int));
        attributes.Columns.Add("IsRequired", typeof(bool));
        attributes.Columns.Add("TemplateCode", typeof(string));
        foreach (var a in command.Attributes ?? [])
        {
            attributes.Rows.Add(a.AttributeId, a.SortOrder, a.IsRequired, a.TemplateCode.Trim());
        }

        var levels = new DataTable();
        levels.Columns.Add("Level", typeof(byte));
        levels.Columns.Add("Slot", typeof(byte));
        levels.Columns.Add("Source", typeof(byte));
        levels.Columns.Add("GroupDepth", typeof(byte));
        foreach (var l in command.StockLevels ?? [])
        {
            levels.Rows.Add(l.Level, l.Slot, l.Source, (object?)l.GroupDepth ?? DBNull.Value);
        }

        var defaults = new DataTable();
        defaults.Columns.Add("Slot", typeof(byte));
        defaults.Columns.Add("ValueId", typeof(int));
        foreach (var d in (command.Defaults ?? []).DistinctBy(x => (x.Slot, x.ValueId)))
        {
            defaults.Rows.Add(d.Slot, d.ValueId);
        }

        return session.Connection.QuerySingleAsync<ItemFamilySaved>(Command("core.usp_ItemFamily_Save", new
        {
            command.Id, command.Code, command.Name, command.CnCode, command.IsActive, command.Axis1AttributeId, command.Axis2AttributeId, command.Axis3AttributeId,
            command.VariantCreationMode, command.CollapseSingleGroup, command.NameTemplate, command.SkuTemplate,
            Attributes = attributes.AsTableValuedParameter("core.FamilyAttributeList"),
            StockLevels = levels.AsTableValuedParameter("core.FamilyStockLevelList"),
            Defaults = defaults.AsTableValuedParameter("core.SlotValueList"),
            command.RowVersion, UserId = userId,
        }, ct));
    }

    public async Task<ItemFamilyCnPreviewDto> PreviewCnAsync(int id, string? cnCode, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<(int? WillChange, int? KeepOwn)>(Command("core.usp_ItemFamily_CnPreview", new { Id = id, CnCode = cnCode }, ct))
            .ConfigureAwait(false);
        return new ItemFamilyCnPreviewDto(row.WillChange ?? 0, row.KeepOwn ?? 0);
    }

    public Task<SavedEntity> SetItemFamilyAsync(int itemId, int? familyId, bool resetCnCode, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SavedEntity>(Command("core.usp_Item_SetFamily", new { ItemId = itemId, FamilyId = familyId, ResetCnCode = resetCnCode, UserId = userId }, ct));

    public Task<SavedEntity> SaveTradeInfoAsync(int itemId, string? countryOfOriginCode, byte[]? rowVersion, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SavedEntity>(Command("core.usp_ItemTradeInfo_Save",
            new { ItemId = itemId, CountryOfOriginCode = countryOfOriginCode, RowVersion = rowVersion, UserId = userId }, ct));

    private CommandDefinition Command(string procedure, object? parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);
}

internal sealed record FamilyHead(int Id, string Code, string Name, string? CnCode, bool IsActive, byte[] RowVersion, int? Axis1AttributeId, int? Axis2AttributeId, int? Axis3AttributeId,
    byte VariantCreationMode, bool CollapseSingleGroup, string? NameTemplate, string? SkuTemplate, DateTime? LockedAt, int ActiveItems, int FollowingItems);
