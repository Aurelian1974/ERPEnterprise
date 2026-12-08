using Erp.Core.Contracts;

namespace Erp.FixedAssets.Contracts;

/// <summary>Pragul de incadrare si clasificarea, folosite de Achizitii (A5) si Stocuri la propunerea tipului de linie (02.15 M1 6).</summary>
public interface IAssetThresholdPolicy
{
    /// <summary>Pragul in vigoare la data data, in lei, fara TVA; null daca firma nu are prag (modulul neinitializat).</summary>
    Task<decimal?> GetThresholdAsync(int companyId, DateOnly date, CancellationToken ct);

    /// <summary>Propune incadrarea unei linii de achizitie: mijloc fix, obiect de inventar, investitie sau cheltuiala.</summary>
    Task<AssetClassificationProposalDto> ProposeAsync(AssetClassificationRequestDto request, CancellationToken ct);
}

/// <summary>O linie de achizitie de incadrat: valoarea unei bucati in lei, fara TVA; grupa propusa (de pe articol), daca exista.</summary>
public sealed record AssetClassificationRequestDto(
    int CompanyId, DateOnly DocumentDate, int ItemId, int? ItemVariantId, decimal UnitValueRon, decimal Quantity, int? UsefulLifeMonthsHint,
    int? AssetGroupId = null);

public sealed record AssetClassificationProposalDto(AssetProposalKind Kind, int? AssetGroupId, int? ClassificationId, decimal? ThresholdRon,
    bool BelowThreshold, string Reason);

public enum AssetProposalKind : byte
{
    Expense = 0,
    FixedAsset = 1,
    Construction = 2,
    InventoryObject = 3,
}

/// <summary>Catalogul HG 2139/2004 si grupele firmei, pentru ecranele altor module (de exemplu A5, linia de imobilizare).</summary>
public interface IAssetCatalogQueries
{
    Task<IReadOnlyList<AssetGroupDto>> GetGroupsAsync(int companyId, bool activeOnly, CancellationToken ct);

    Task<ClassificationDto?> GetClassificationAsync(int classificationId, CancellationToken ct);
}

public sealed record AssetGroupDto(int Id, string Code, string Name, byte Nature, string AssetAccountCode, string? DepreciationAccountCode,
    int? DefaultClassificationId, bool IsActive);

public sealed record ClassificationDto(int Id, string Code, string Name, decimal? MinLifeYears, decimal? MaxLifeYears, byte FiscalCategory, bool IsSelectable,
    DateOnly? ValidTo);

/// <summary>
/// O grupa de mijloace fixe a fost creata, modificata sau dezactivata (02.15 M1 5.1). Consumatori: Finantele C2 (cache-ul rezolvarii conturilor) si
/// Achizitiile (propunerea pe linie).
/// </summary>
public sealed record GrupaMijloaceFixeModificata(int AssetGroupId, string Code, byte Nature, string AssetAccountCode, string? DepreciationAccountCode,
    bool IsActive) : IntegrationEvent;

/// <summary>Un rand nou de prag (02.15 M1 5.1). Consumatori: Achizitiile A5 si Stocurile (incadrarea articolelor noi).</summary>
public sealed record PragMijloaceFixeModificat(DateOnly ValidFrom, decimal Amount) : IntegrationEvent;
