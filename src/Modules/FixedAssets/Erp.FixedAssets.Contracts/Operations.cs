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

/// <summary>O fisa conservata sau repusa: regimurile suspendate (BOOK, TAX, IFRS), luna de la care si lunile suspendate (la repunere).</summary>
public sealed record ConservedAsset(long AssetId, string InventoryNumber, IReadOnlyList<string> SuspendedBooks, DateOnly? SuspendedFrom,
    short SuspendedMonths);

/// <summary>
/// Validarea (sau stornarea, IsReversal) unei puneri in conservare (02.15 M4 5): fisele, regimurile suspendate, luna efectului. Fara nota contabila.
/// Consumatori: M3 (planul, scris in aceeasi tranzactie), M7.
/// </summary>
public sealed record MijlocFixConservat(long AssetConservationId, string Number, DateOnly DocumentDate, DateOnly EffectiveMonth, bool IsReversal,
    IReadOnlyList<ConservedAsset> Assets) : IntegrationEvent;

/// <summary>Validarea (sau stornarea) unei repuneri in functiune (02.15 M4 5): fisele, regimurile reluate si lunile suspendate.</summary>
public sealed record MijlocFixRepusInFunctiune(long AssetConservationId, string Number, DateOnly DocumentDate, DateOnly EffectiveMonth, bool IsReversal,
    IReadOnlyList<ConservedAsset> Assets) : IntegrationEvent;

/// <summary>
/// Validarea (sau stornarea) unei compuneri (MERGE) ori descompuneri (SPLIT) (02.15 M4 5): sumele mutate pe fisa si regim (MERGE_/SPLIT_OUT pe
/// surse, _IN pe fisele rezultate; cu semn opus la stornare). Sursele si tintele sunt din aceeasi grupa, deci fara nota. Consumatori: C2, M7.
/// </summary>
public sealed record MijlocFixRestructurat(long AssetRestructureId, string Number, string RestructureKind, DateOnly DocumentDate, DateOnly EffectiveMonth,
    bool IsReversal, IReadOnlyList<AssetValueDelta> Assets) : IntegrationEvent;

/// <summary>
/// Valorile unei fise la iesire pe un regim (02.15 M5 5): brutul, amortizarea cumulata (cu cota lunii iesirii, din care cota scrisa de iesire),
/// deprecierea, rezerva din reevaluare transferata, valoarea neta si venitul liniei (pretul facturii, valoarea de aport), cand exista.
/// </summary>
public sealed record DisposedAssetValue(long AssetId, string InventoryNumber, string BookCode, decimal GrossValue, decimal AccumulatedDepreciation,
    decimal ExitDepreciation, decimal Impairment, decimal RevaluationReserve, decimal NetValue, decimal? IncomeAmount);

/// <summary>
/// Validarea (sau stornarea, IsReversal) unei iesiri (02.15 M5 5): tranzactia (IMF-CAS, IMF-VZ...), felul (SALE, SCRAP, SHORTAGE, DONATION,
/// CONTRIBUTION, GROUP, TO_OB), data, partenerul si valorile pe fisa si regim. Accounting (numai BOOK): componenta AssetDisposal cu operatia
/// EXIT_DEPRECIATION, DISPOSAL_DEPRECIATION, DISPOSAL_IMPAIRMENT, DISPOSAL_NET (DONATION_NET la donatie, CONTRIBUTION_NET la aport, cu
/// CONTRIBUTION_GAIN/CONTRIBUTION_LOSS si componenta AssetContribution pentru titluri), DISPOSAL_RESERVE. Consumatori: C2 (nota), C4, M3, M7, 02.13.
/// </summary>
public sealed record MijlocFixIesit(long AssetDisposalId, string Number, string TransactionCode, string DisposalKind, DateOnly DocumentDate, int? PartnerId,
    bool IsReversal, IReadOnlyList<DisposedAssetValue> Assets) : IntegrationEvent, IAccountable
{
    public AccountingPayload? Accounting { get; init; }

    /// <summary>Donatia marcata ca sponsorizare (M5.5): C4 o citeste pentru plafonul sponsorizarii si exceptia de la livrarea fara plata.</summary>
    public bool IsSponsorship { get; init; }

    /// <summary>Transferul fara plata (donatia, M5.5): C4 decide TVA-ul livrarii asimilate (Codul fiscal art. 270 alin. 4 lit. b, alin. 8).</summary>
    public bool IsFreeSupply { get; init; }
}
