using System.Data;
using System.Globalization;
using Dapper;
using Erp.Core.Application.Properties;
using Erp.Core.Contracts;

namespace Erp.Core.Infrastructure.Data;

/// <summary>Proprietatile entitatilor altor module prin core.usp_EntityProperty_* (NET-06), in tranzactia sesiunii.</summary>
public sealed class EntityPropertyStore(IDbSession session) : IEntityPropertyStore
{
    public async Task<EntityPropertiesDto> GetAsync(string entityType, long entityId, int companyId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(new CommandDefinition("core.usp_EntityProperty_Get",
            new { EntityType = Type(entityType), EntityId = entityId, CompanyId = companyId }, session.Transaction, commandType: CommandType.StoredProcedure,
            cancellationToken: ct)).ConfigureAwait(false);
        var definitions = (await grid.ReadAsync<DefinitionRow>().ConfigureAwait(false))
            .Select(d => new EntityPropertyDefinitionDto(d.Id, d.Code, d.Name, d.DataType, d.Section, d.SortOrder, d.IsRequired)).ToList();
        var options = (await grid.ReadAsync<EntityPropertyOptionDto>().ConfigureAwait(false)).ToList();
        var users = (await grid.ReadAsync<EntityPropertyUserDto>().ConfigureAwait(false)).ToList();
        var values = (await grid.ReadAsync<ValueRow>().ConfigureAwait(false))
            .Select(v => new EntityPropertyValue(v.PropertyDefinitionId, v.ValueText, v.ValueNumber?.ToString("0.######", CultureInfo.InvariantCulture),
                v.ValueDate is { } date ? DateOnly.FromDateTime(date) : null, v.ValueBool, v.ValueOptionId, v.ValueUserId)).ToList();
        return new EntityPropertiesDto(definitions, options, users, values);
    }

    public Task SaveAsync(string entityType, long entityId, int companyId, IReadOnlyList<EntityPropertyValue> values, int userId, CancellationToken ct)
    {
        var table = new DataTable();
        table.Columns.Add("PropertyDefinitionId", typeof(int));
        table.Columns.Add("ValueText", typeof(string));
        table.Columns.Add("ValueNumber", typeof(decimal));
        table.Columns.Add("ValueDate", typeof(DateTime));
        table.Columns.Add("ValueBool", typeof(bool));
        table.Columns.Add("ValueOptionId", typeof(int));
        table.Columns.Add("ValueUserId", typeof(int));
        foreach (var v in values)
        {
            table.Rows.Add(v.PropertyDefinitionId, (object?)v.ValueText ?? DBNull.Value,
                v.ValueNumber is null ? DBNull.Value : decimal.Parse(v.ValueNumber, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture),
                v.ValueDate is { } date ? date.ToDateTime(TimeOnly.MinValue) : DBNull.Value,
                (object?)v.ValueBool ?? DBNull.Value, (object?)v.ValueOptionId ?? DBNull.Value, (object?)v.ValueUserId ?? DBNull.Value);
        }

        return session.Connection.ExecuteAsync(new CommandDefinition("core.usp_EntityProperty_Save", new
        {
            EntityType = Type(entityType), EntityId = entityId, CompanyId = companyId,
            Properties = table.AsTableValuedParameter("core.PropertyValueList"), UserId = userId,
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));
    }

    private static DbString Type(string entityType) => new() { Value = entityType, Length = 20, IsAnsi = true };

    private sealed record DefinitionRow(int Id, string Code, string Name, byte DataType, byte AppliesTo, string Section, int SortOrder, bool IsRequired,
        bool IsFilterable);

    private sealed record ValueRow(int PropertyDefinitionId, string? ValueText, decimal? ValueNumber, DateTime? ValueDate, bool? ValueBool, int? ValueOptionId,
        int? ValueUserId);
}
