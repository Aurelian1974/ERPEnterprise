using Erp.Core.Contracts;

namespace Erp.Inventory.Contracts;

/// <summary>
/// O rezervare creata, ajustata, prelungita, expirata, anulata sau preluata (02.05, S5 5.1). Cantitatile in UM de baza: QtyReserved = cat e
/// blocat acum (nelivrat), QtyWaiting = cat asteapta marfa. Consumatori: Vanzari, WMS, e-commerce.
/// </summary>
public sealed record RezervareModificata(long ReservationId, string SourceModule, string SourceDocumentType, long SourceDocumentId, long SourceLineId,
    int WarehouseId, int? DepotId, int ItemVariantId, int? LotId, int? SerialId, ReservationKind Kind, decimal QtyRequested, decimal QtyReserved,
    decimal QtyWaiting, decimal QtyConsumed, ReservationStatus Status, string? Reason) : IntegrationEvent;

/// <summary>
/// O rezervare ramasa fara marfa (02.05, S5 5.1, 3.6): faptul POS, lotul devenit nedisponibil, minusul de inventar; cantitatea descoperita
/// trece in asteptare. Consumatori: Vanzari (data de risc a livrarilor), Notificari.
/// </summary>
public sealed record RezervareNeacoperita(long ReservationId, string SourceModule, string SourceDocumentType, long SourceDocumentId, long SourceLineId,
    int WarehouseId, int ItemVariantId, int? LotId, decimal QtyUncovered, string Cause) : IntegrationEvent;
