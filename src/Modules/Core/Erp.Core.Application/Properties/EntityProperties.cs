using Erp.Core.Application.Partners;
using Erp.Core.Contracts;

namespace Erp.Core.Application.Properties;

/// <summary>Portul store-ului pentru proprietatile entitatilor altor module (core.usp_EntityProperty_*).</summary>
public interface IEntityPropertyStore
{
    Task<EntityPropertiesDto> GetAsync(string entityType, long entityId, int companyId, CancellationToken ct);

    Task SaveAsync(string entityType, long entityId, int companyId, IReadOnlyList<EntityPropertyValue> values, int userId, CancellationToken ct);
}

/// <summary>Valorile proprietatilor unei entitati a altui modul, cu aceleasi reguli ca la parteneri si articole (02.01 3.2).</summary>
internal sealed class EntityPropertyService(IEntityPropertyStore store, ICurrentContext context) : IEntityPropertyService
{
    public Task<EntityPropertiesDto> GetAsync(string entityType, long entityId, CancellationToken ct) =>
        store.GetAsync(Known(entityType), entityId, context.CompanyId, ct);

    public async Task SaveAsync(string entityType, long entityId, IReadOnlyList<EntityPropertyValue> values, CancellationToken ct)
    {
        var current = await store.GetAsync(Known(entityType), entityId, context.CompanyId, ct).ConfigureAwait(false);
        var lookups = new PartnerLookupsDto([],
            [.. current.Definitions.Select(d => new PropertyDefinitionDto(d.Id, d.Code, d.Name, d.DataType, 3, d.Section, d.SortOrder, d.IsRequired, false))],
            [.. current.Options.Select(o => new PropertyOptionDto(o.Id, o.PropertyDefinitionId, o.Code, o.Label, o.IsActive))],
            [.. current.Users.Select(u => new UserOptionDto(u.Id, u.DisplayName))], []);
        var trimmed = values.Select(v => new PartnerPropertyValue(v.PropertyDefinitionId, v.ValueText?.Trim(), v.ValueNumber?.Trim(), v.ValueDate, v.ValueBool,
            v.ValueOptionId, v.ValueUserId)).ToList();
        PartnerPropertyRules.Validate(trimmed, lookups, _ => true);
        await store.SaveAsync(entityType, entityId, context.CompanyId,
            [.. trimmed.Select(v => new EntityPropertyValue(v.PropertyDefinitionId, v.ValueText, v.ValueNumber, v.ValueDate, v.ValueBool, v.ValueOptionId,
                v.ValueUserId))], context.UserId, ct).ConfigureAwait(false);
    }

    private static string Known(string entityType) => entityType == PropertyEntities.Asset
        ? entityType
        : throw new ErpValidationException(new Dictionary<string, string[]> { ["entityType"] = ["Entitatea nu are proprietăți."] });
}
