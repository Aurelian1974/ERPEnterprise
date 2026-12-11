namespace Erp.Core.Contracts;

// Proprietatile configurabile ale Nucleului (02.01 3.2) pe entitatile altor module: prima este Asset, datele tehnice ale fisei de mijloc fix
// (02.15 M2, pasul M2.7e). Definitiile se administreaza in Configurare › Proprietati; modulul entitatii citeste si salveaza valorile prin acest port.

public static class PropertyEntities
{
    public const string Asset = "Asset";
}

/// <summary>O definitie activa. DataType: 1 text, 2 numar, 3 data, 4 da/nu, 5 lista, 6 lista multipla, 7 utilizator.</summary>
public sealed record EntityPropertyDefinitionDto(int Id, string Code, string Name, byte DataType, string Section, int SortOrder, bool IsRequired);

public sealed record EntityPropertyOptionDto(int Id, int PropertyDefinitionId, string Code, string Label, bool IsActive);

public sealed record EntityPropertyUserDto(int Id, string DisplayName);

/// <summary>O valoare: o singura coloana completata dupa tip; numarul ca text invariant; listele multiple au cate o valoare pe optiune.</summary>
public sealed record EntityPropertyValue(int PropertyDefinitionId, string? ValueText = null, string? ValueNumber = null, DateOnly? ValueDate = null,
    bool? ValueBool = null, int? ValueOptionId = null, int? ValueUserId = null);

public sealed record EntityPropertiesDto(IReadOnlyList<EntityPropertyDefinitionDto> Definitions, IReadOnlyList<EntityPropertyOptionDto> Options,
    IReadOnlyList<EntityPropertyUserDto> Users, IReadOnlyList<EntityPropertyValue> Values);

/// <summary>
/// Citirea si salvarea valorilor proprietatilor unei entitati a altui modul, pentru firma curenta. SaveAsync verifica tipul, optiunile si
/// proprietatile obligatorii (ErpValidationException cu cheile „properties.{id}”) si inlocuieste valorile, in tranzactia comenzii apelantului;
/// modulul verifica inainte accesul la entitate.
/// </summary>
public interface IEntityPropertyService
{
    Task<EntityPropertiesDto> GetAsync(string entityType, long entityId, CancellationToken ct);

    Task SaveAsync(string entityType, long entityId, IReadOnlyList<EntityPropertyValue> values, CancellationToken ct);

    /// <summary>
    /// Copiaza valorile entitatii firmei curente la entitatea altei firme (de exemplu fisa transferata in grup, 02.15 M5 3.6): proprietatea si optiunea
    /// dupa cod, numai cele active si vizibile in firma tinta; cele fara pereche se sar. Fara verificarea obligatoriilor: tinta e o ciorna.
    /// </summary>
    Task CopyAsync(string entityType, long fromEntityId, int toCompanyId, long toEntityId, CancellationToken ct);
}
