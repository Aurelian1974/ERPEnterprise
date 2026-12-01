using Erp.Core.Contracts;

namespace Erp.Inventory.Contracts;

/// <summary>
/// Pornirea unui inventar (02.05, S6 5.1): gestiunea, tipul, momentul de referinta, modul de blocare si perimetrul (variantele selectiei; gol =
/// toata gestiunea). Consumatori: WMS (blocheaza celulele), POS (avertizare), Notificari.
/// </summary>
public sealed record InventarPornit(long InventoryCountId, string Number, int WarehouseId, InventoryCountType CountType, DateTime ReferenceAt,
    CountFreezeMode FreezeMode, IReadOnlyList<int> ScopeItemVariantIds) : IntegrationEvent;

/// <summary>
/// Finalizarea unui inventar (02.05, S6 5.1): documentul de diferente (DI) si SL-ul corectiilor de lot, datele si totalurile pe moduri, la cost.
/// Consumatori: C3 (registrul-inventar), Raportare, S1 (predarea).
/// </summary>
public sealed record InventarFinalizat(long InventoryCountId, string Number, int WarehouseId, InventoryCountType CountType, int? HandoverId,
    string? DifferenceNumber, string? LotChangeNumber, DateOnly ReferenceDate, DateOnly AccountingDate, decimal PlusValue, decimal MinusValue,
    decimal ShrinkageValue, decimal CompensatedValue, decimal LotCorrectionValue, decimal ChargeableValue, decimal NonChargeableValue) : IntegrationEvent;

/// <summary>O imputare a inventarului pe o persoana (02.05, S6 5.1): angajatul sau partenerul, valoarea fara TVA si TVA-ul. Consumatori: Finante (4282), HR.</summary>
public sealed record ImputareInventar(long InventoryCountId, string Number, int WarehouseId, int? EmployeeId, int? PartnerId, decimal Amount, decimal VatAmount,
    string Reason) : IntegrationEvent;

public sealed record DepreciationProposalLine(int ItemVariantId, string VariantCode, int? LotId, string? LotCode, string? CkuCode, decimal Qty, decimal Value,
    decimal Percent, string Reason);

/// <summary>Propunerile de depreciere ale comisiei (02.05, S6 3.8, 5.1), fara miscare de stoc. Consumator: C2 (ajustarea 397).</summary>
/// <remarks>SourceKind 1 inventarul (SourceId = inventarul), 2 vechimea stocului (SourceId = propunerea aprobata, S7 3.4).</remarks>
public sealed record PropunereDepreciere(byte SourceKind, long SourceId, string Number, int WarehouseId, IReadOnlyList<DepreciationProposalLine> Lines)
    : IntegrationEvent;
