using System.Globalization;
using Dapper;
using Erp.Core.Application.Properties;
using Erp.Core.Contracts;
using Erp.Data;

namespace Erp.Core.Infrastructure.Data;

/// <summary>Proprietatile entitatilor altor module prin core.usp_EntityProperty_* (NET-06), in tranzactia sesiunii.</summary>
public sealed class EntityPropertyStore(IDbSession session) : IEntityPropertyStore
{
    public async Task<EntityPropertiesDto> GetAsync(string entityType, long entityId, int companyId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("core.usp_EntityProperty_Get",
            new { EntityType = Type(entityType), EntityId = entityId, CompanyId = companyId }, ct)).ConfigureAwait(false);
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
        var table = Tvp.Create(("PropertyDefinitionId", typeof(int)), ("ValueText", typeof(string)), ("ValueNumber", typeof(decimal)),
            ("ValueDate", typeof(DateTime)), ("ValueBool", typeof(bool)), ("ValueOptionId", typeof(int)), ("ValueUserId", typeof(int)));
        foreach (var v in values)
        {
            table.AddRow(v.PropertyDefinitionId, v.ValueText,
                v.ValueNumber is null ? null : decimal.Parse(v.ValueNumber, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture),
                v.ValueDate is { } date ? date.ToDateTime(TimeOnly.MinValue) : null,
                v.ValueBool, v.ValueOptionId, v.ValueUserId);
        }

        return session.Connection.ExecuteAsync(session.Proc("core.usp_EntityProperty_Save", new
        {
            EntityType = Type(entityType), EntityId = entityId, CompanyId = companyId,
            Properties = table.AsTableValuedParameter("core.PropertyValueList"), UserId = userId,
        }, ct));
    }

    private static DbString Type(string entityType) => new() { Value = entityType, Length = 20, IsAnsi = true };

    private sealed record DefinitionRow(int Id, string Code, string Name, byte DataType, byte AppliesTo, string Section, int SortOrder, bool IsRequired,
        bool IsFilterable);

    private sealed record ValueRow(int PropertyDefinitionId, string? ValueText, decimal? ValueNumber, DateTime? ValueDate, bool? ValueBool, int? ValueOptionId,
        int? ValueUserId);
}
