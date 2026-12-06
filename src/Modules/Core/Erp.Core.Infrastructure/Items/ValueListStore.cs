using System.Data;
using Dapper;
using Erp.Core.Application.Items;
using Erp.Core.Application.Organization;
using Erp.Core.Contracts;

namespace Erp.Core.Infrastructure.Items;

/// <summary>Listele de valori, grupele, valorile si definitiile atributelor (core.usp_ValueList*, usp_ItemAttributeDefinition_*; A3).</summary>
public sealed class ValueListStore(IDbSession session) : IValueListStore
{
    public async Task<IReadOnlyList<ValueListDto>> ListAsync(CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<ValueListDto>(Command("core.usp_ValueList_List", null, ct)).ConfigureAwait(false)];

    public async Task<ValueListDetailDto> GetAsync(int id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("core.usp_ValueList_Get", new { Id = id }, ct)).ConfigureAwait(false);
        var list = await grid.ReadSingleAsync<ValueListDto>().ConfigureAwait(false);
        var groups = (await grid.ReadAsync<ValueListGroupDto>().ConfigureAwait(false)).ToList();
        var values = (await grid.ReadAsync<ValueListValueDto>().ConfigureAwait(false)).ToList();
        return new ValueListDetailDto(list, groups, values);
    }

    public Task<SavedEntity> SaveListAsync(SaveValueList command, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SavedEntity>(Command("core.usp_ValueList_Save", new
        {
            command.Id, command.Code, command.Name, command.ProducerPartnerId, command.IsActive, command.RowVersion, UserId = userId,
        }, ct));

    public Task<SavedEntity> SaveGroupAsync(SaveValueListGroup command, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SavedEntity>(Command("core.usp_ValueListGroup_Save", new
        {
            command.Id, command.ValueListId, command.ParentId, command.Code, command.Name, command.SortOrder, command.IsActive, command.RowVersion, UserId = userId,
        }, ct));

    public Task<SavedEntity> SaveValueAsync(SaveValueListValue command, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SavedEntity>(Command("core.usp_ValueListValue_Save", new
        {
            command.Id, command.ValueListId, command.GroupId, command.Code, command.Name, command.ColorHex, command.SortOrder, command.IsActive, command.RowVersion, UserId = userId,
        }, ct));

    public async Task<IReadOnlyList<ItemAttributeDefinitionDto>> ListAttributesAsync(CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<ItemAttributeDefinitionDto>(Command("core.usp_ItemAttributeDefinition_List", null, ct)).ConfigureAwait(false)];

    public Task<SavedEntity> SaveAttributeAsync(SaveItemAttributeDefinition command, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SavedEntity>(Command("core.usp_ItemAttributeDefinition_Save", new
        {
            command.Id, command.Code, command.Name, command.DataType, command.ValueListId, command.MeasureSystemListId, command.UomId, command.SortOrder, command.IsActive,
            command.RowVersion, UserId = userId,
        }, ct));

    private CommandDefinition Command(string procedure, object? parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);
}
