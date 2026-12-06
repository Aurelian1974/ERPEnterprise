using System.Data;
using Dapper;
using Erp.Core.Application.Items;
using Erp.Core.Application.Organization;
using Erp.Core.Contracts;

namespace Erp.Core.Infrastructure.Items;

/// <summary>Modelul articolului, paleta grupei si variantele pe sloturi (core.usp_ItemModel_*, usp_ItemGroupPalette_*, usp_ItemVariant_*; NET-06) si serviciul pentru celelalte module.</summary>
public sealed class ItemVariantStore(IDbSession session, ICurrentContext context) : IItemVariantStore, IItemVariantService
{
    public async Task<ItemModelDto> GetModelAsync(int itemId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("core.usp_ItemModel_Get", new { ItemId = itemId }, ct)).ConfigureAwait(false);
        var header = await grid.ReadSingleAsync<ItemModelHeaderDto>().ConfigureAwait(false);
        var slots = (await grid.ReadAsync<ItemSlotDto>().ConfigureAwait(false)).ToList();
        var attributes = (await grid.ReadAsync<ItemModelAttributeDto>().ConfigureAwait(false)).ToList();
        var allowed = (await grid.ReadAsync<SlotValueInput>().ConfigureAwait(false)).ToList();
        var palette = (await grid.ReadAsync<SlotValueInput>().ConfigureAwait(false)).ToList();
        return new ItemModelDto(header, slots, attributes, allowed, palette);
    }

    public Task<SavedEntity> SaveModelAsync(SaveItemModel command, int userId, CancellationToken ct)
    {
        var attributes = new DataTable();
        attributes.Columns.Add("AttributeId", typeof(int));
        attributes.Columns.Add("NumberValue", typeof(decimal));
        attributes.Columns.Add("TextValue", typeof(string));
        attributes.Columns.Add("ValueId", typeof(int));
        attributes.Columns.Add("MeasureSystemValueId", typeof(int));
        foreach (var a in command.Attributes)
        {
            attributes.Rows.Add(a.AttributeId, (object?)a.NumberValue ?? DBNull.Value, (object?)a.TextValue ?? DBNull.Value, (object?)a.ValueId ?? DBNull.Value,
                (object?)a.MeasureSystemValueId ?? DBNull.Value);
        }

        var allowed = new DataTable();
        allowed.Columns.Add("Slot", typeof(byte));
        allowed.Columns.Add("ValueId", typeof(int));
        foreach (var v in command.Allowed.DistinctBy(x => (x.Slot, x.ValueId)))
        {
            allowed.Rows.Add(v.Slot, v.ValueId);
        }

        return session.Connection.QuerySingleAsync<SavedEntity>(Command("core.usp_ItemModel_Save", new
        {
            command.ItemId, Attributes = attributes.AsTableValuedParameter("core.ItemAttributeValueInputList"),
            Allowed = allowed.AsTableValuedParameter("core.SlotValueList"), command.ApplyDefaults, UserId = userId,
        }, ct));
    }

    public async Task<IReadOnlyList<ItemGroupPaletteValueDto>> GetPaletteAsync(int itemGroupId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<ItemGroupPaletteValueDto>(Command("core.usp_ItemGroupPalette_Get", new { ItemGroupId = itemGroupId }, ct)).ConfigureAwait(false)];

    public Task<int> SavePaletteAsync(int itemGroupId, IReadOnlyList<int> valueIds, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(Command("core.usp_ItemGroupPalette_Save", new { ItemGroupId = itemGroupId, ValueIds = IdTable(valueIds), UserId = userId }, ct));

    public async Task<ItemVariantPageDto> ListVariantsAsync(int itemId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("core.usp_ItemVariant_List", new { ItemId = itemId }, ct)).ConfigureAwait(false);
        var variants = (await grid.ReadAsync<ItemVariantItemDto>().ConfigureAwait(false)).ToList();
        var slots = (await grid.ReadAsync<ItemVariantSlotDto>().ConfigureAwait(false)).ToList();
        var allowed = (await grid.ReadAsync<ItemAllowedValueDto>().ConfigureAwait(false)).ToList();
        return new ItemVariantPageDto(variants, slots, allowed);
    }

    public Task<int> GenerateAsync(int itemId, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(Command("core.usp_ItemVariant_Generate", new { ItemId = itemId, UserId = userId }, ct));

    public Task<EnsuredVariant> EnsureAsync(int itemId, int? value1, int? value2, int? value3, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<EnsuredVariant>(Command("core.usp_ItemVariant_Ensure", new { ItemId = itemId, Value1 = value1, Value2 = value2, Value3 = value3, UserId = userId }, ct));

    // IItemVariantService (celelalte module): utilizatorul vine din contextul curent.
    public Task<EnsuredVariant> EnsureAsync(int itemId, int? value1, int? value2, int? value3, CancellationToken ct) =>
        EnsureAsync(itemId, value1, value2, value3, context.UserId, ct);

    public Task<SavedEntity> SaveVariantAsync(SaveItemVariant command, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SavedEntity>(Command("core.usp_ItemVariant_Save", new
        {
            command.Id, command.ItemId, command.Code, command.Name, command.IsActive, command.RowVersion, UserId = userId,
        }, ct));

    public Task MarkUsedAsync(int variantId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("core.usp_ItemVariant_MarkUsed", new { VariantId = variantId }, ct));

    private static DataTable IdTable(IEnumerable<int> ids)
    {
        var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        foreach (var id in ids)
        {
            table.Rows.Add(id);
        }

        return table;
    }

    private CommandDefinition Command(string procedure, object? parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);
}
