using System.Data;
using Dapper;
using Erp.Core.Application.Items;
using Erp.Core.Application.Organization;
using Erp.Core.Contracts;
using Erp.Data;

namespace Erp.Core.Infrastructure.Items;

/// <summary>Modelul articolului, paleta grupei si variantele pe sloturi (core.usp_ItemModel_*, usp_ItemGroupPalette_*, usp_ItemVariant_*; NET-06) si serviciul pentru celelalte module.</summary>
public sealed class ItemVariantStore(IDbSession session, ICurrentContext context) : IItemVariantStore, IItemVariantService
{
    public async Task<ItemModelDto> GetModelAsync(int itemId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("core.usp_ItemModel_Get", new { ItemId = itemId }, ct)).ConfigureAwait(false);
        var header = await grid.ReadSingleAsync<ItemModelHeaderDto>().ConfigureAwait(false);
        var slots = (await grid.ReadAsync<ItemSlotDto>().ConfigureAwait(false)).ToList();
        var attributes = (await grid.ReadAsync<ItemModelAttributeDto>().ConfigureAwait(false)).ToList();
        var allowed = (await grid.ReadAsync<SlotValueInput>().ConfigureAwait(false)).ToList();
        var palette = (await grid.ReadAsync<SlotValueInput>().ConfigureAwait(false)).ToList();
        return new ItemModelDto(header, slots, attributes, allowed, palette);
    }

    public Task<SavedEntity> SaveModelAsync(SaveItemModel command, int userId, CancellationToken ct)
    {
        var attributes = Tvp.Create(("AttributeId", typeof(int)), ("NumberValue", typeof(decimal)), ("TextValue", typeof(string)),
            ("ValueId", typeof(int)), ("MeasureSystemValueId", typeof(int)));
        foreach (var a in command.Attributes)
        {
            attributes.AddRow(a.AttributeId, a.NumberValue, a.TextValue, a.ValueId,
                a.MeasureSystemValueId);
        }

        var allowed = Tvp.Create(("Slot", typeof(byte)), ("ValueId", typeof(int)));
        foreach (var v in command.Allowed.DistinctBy(x => (x.Slot, x.ValueId)))
        {
            allowed.AddRow(v.Slot, v.ValueId);
        }

        return session.Connection.QuerySingleAsync<SavedEntity>(session.Proc("core.usp_ItemModel_Save", new
        {
            command.ItemId, Attributes = attributes.AsTableValuedParameter("core.ItemAttributeValueInputList"),
            Allowed = allowed.AsTableValuedParameter("core.SlotValueList"), command.ApplyDefaults, UserId = userId,
        }, ct));
    }

    public async Task<IReadOnlyList<ItemGroupPaletteValueDto>> GetPaletteAsync(int itemGroupId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<ItemGroupPaletteValueDto>(session.Proc("core.usp_ItemGroupPalette_Get", new { ItemGroupId = itemGroupId }, ct)).ConfigureAwait(false)];

    public Task<int> SavePaletteAsync(int itemGroupId, IReadOnlyList<int> valueIds, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(session.Proc("core.usp_ItemGroupPalette_Save", new { ItemGroupId = itemGroupId, ValueIds = Tvp.Ids(valueIds, "core.IdList"), UserId = userId }, ct));

    public async Task<ItemVariantPageDto> ListVariantsAsync(int itemId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("core.usp_ItemVariant_List", new { ItemId = itemId }, ct)).ConfigureAwait(false);
        var variants = (await grid.ReadAsync<ItemVariantItemDto>().ConfigureAwait(false)).ToList();
        var slots = (await grid.ReadAsync<ItemVariantSlotDto>().ConfigureAwait(false)).ToList();
        var allowed = (await grid.ReadAsync<ItemAllowedValueDto>().ConfigureAwait(false)).ToList();
        return new ItemVariantPageDto(variants, slots, allowed);
    }

    public async Task<IReadOnlyList<ItemVariantOptionDto>> SearchVariantsAsync(string? search, bool? isStockable, int userId, int companyId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<ItemVariantOptionDto>(session.Proc("core.usp_ItemVariant_Search",
            new { Search = search, IsStockable = isStockable, UserId = userId, CompanyId = companyId }, ct)).ConfigureAwait(false)];

    public Task<int> GenerateAsync(int itemId, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(session.Proc("core.usp_ItemVariant_Generate", new { ItemId = itemId, UserId = userId }, ct));

    public Task<EnsuredVariant> EnsureAsync(int itemId, int? value1, int? value2, int? value3, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<EnsuredVariant>(session.Proc("core.usp_ItemVariant_Ensure", new { ItemId = itemId, Value1 = value1, Value2 = value2, Value3 = value3, UserId = userId }, ct));

    // IItemVariantService (celelalte module): utilizatorul vine din contextul curent.
    public Task<EnsuredVariant> EnsureAsync(int itemId, int? value1, int? value2, int? value3, CancellationToken ct) =>
        EnsureAsync(itemId, value1, value2, value3, context.UserId, ct);

    public Task<SavedEntity> SaveVariantAsync(SaveItemVariant command, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SavedEntity>(session.Proc("core.usp_ItemVariant_Save", new
        {
            command.Id, command.ItemId, command.Code, command.Name, command.IsActive, command.RowVersion, UserId = userId,
        }, ct));

    public Task MarkUsedAsync(int variantId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("core.usp_ItemVariant_MarkUsed", new { VariantId = variantId }, ct));
}
