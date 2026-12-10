using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;

namespace Erp.FixedAssets.Contracts;

/// <summary>
/// Locul unei fise la o data (02.15 M4 6): folosit de M3 (centrul de cost), M6 (bunuri pe persoana), 02.11 HR (fisa de lichidare).
/// Fara licenta Mijloacelor fixe intoarce null, respectiv lista goala.
/// </summary>
public interface IAssetPlacementQuery
{
    Task<AssetPlacementDto?> GetAtAsync(long assetId, DateOnly date, CancellationToken ct);

    Task<IReadOnlyList<AssetPlacementDto>> GetByEmployeeAsync(int employeeId, DateOnly date, CancellationToken ct);
}

public sealed record AssetPlacementDto(long AssetId, string InventoryNumber, string Name, int? LocationId, int? ResponsibleEmployeeId, int? CostCenterId,
    int? DepartmentId, DateOnly ValidFrom, int? CustodyId = null);

/// <summary>Un loc: locatia, responsabilul, centrul de cost, departamentul.</summary>
public sealed record AssetPlace(int? LocationId, int? ResponsibleEmployeeId, int? CostCenterId, int? DepartmentId);

/// <summary>O fisa mutata: locul vechi si cel nou.</summary>
public sealed record AssetMove(long AssetId, string InventoryNumber, AssetPlace From, AssetPlace To);

/// <summary>
/// Validarea (sau stornarea, IsReversal) unui bon de miscare (02.15 M4 5): fisele, locul vechi si nou, data. Nota contabila numai cu analiticele
/// pe loc si gestiune (M4.1b): valoarea bruta, amortizarea si deprecierea trec de pe analiticul vechi pe cel nou. Consumatori: M3 (centrul de cost,
/// citit din fa.AssetPlacement), M7, 02.11 HR, C2.
/// </summary>
public sealed record MijlocFixMutat(long AssetTransferId, string Number, DateOnly TransferDate, bool IsReversal, IReadOnlyList<AssetMove> Assets)
    : IntegrationEvent, IAccountable
{
    public AccountingPayload? Accounting { get; init; }
}

/// <summary>
/// Repartizarea soldurilor pe analiticele de loc si gestiune (02.15 M4 3.1, pasul M4.1c) sau stornarea ei (IsReversal): valoarea bruta, amortizarea
/// si deprecierea BOOK trec de pe contul sintetic al grupei pe analiticul fiecarei fise. Consumator: C2 (nota).
/// </summary>
public sealed record MijloaceFixeRepartizate(long AnalyticAllocationId, string Number, DateOnly AllocationDate, bool IsReversal, int AssetCount)
    : IntegrationEvent, IAccountable
{
    public AccountingPayload? Accounting { get; init; }
}

/// <summary>Efectul unui document de modificare a valorii pe o fisa si un regim (cu semn opus la stornare).</summary>
public sealed record AssetValueDelta(long AssetId, string InventoryNumber, string BookCode, string MovementType, decimal GrossDelta, decimal DepreciationDelta,
    decimal ImpairmentDelta, decimal ReserveDelta);

/// <summary>
/// Validarea (sau stornarea, IsReversal) unui document de modificare a valorii (02.15 M4 5): felul (IMPROVEMENT, IMPAIRMENT...), fisele si sumele pe
/// regim, luna efectului; componentele create apar ca fise proprii. Accounting: componentele pe regimul BOOK (AssetCost la modernizare, cu operatia
/// IMPROVEMENT_INVOICE, IMPROVEMENT_OWN sau IMPROVEMENT_CIP, plus ConstructionCost la decontarea investitiei). Consumatori: C2 (nota), 02.13.
/// </summary>
public sealed record MijlocFixModificat(long AssetValueChangeId, string Number, string ChangeKind, DateOnly DocumentDate, DateOnly EffectiveMonth,
    bool IsReversal, IReadOnlyList<AssetValueDelta> Assets) : IntegrationEvent, IAccountable
{
    public AccountingPayload? Accounting { get; init; }
}
