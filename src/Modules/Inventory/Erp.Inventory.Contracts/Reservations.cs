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

/// <summary>
/// Alocarea automata (sau manuala) a unei cereri in asteptare (02.05, S5 3.3, 5.1): cantitatea alocata acum, ce a ramas in asteptare si intrarea
/// care a declansat-o. Consumatori: Vanzari (notifica agentul: „comanda e acum acoperita complet”).
/// </summary>
public sealed record RezervareAlocata(long ReservationId, string SourceModule, string SourceDocumentType, long SourceDocumentId, long SourceLineId,
    int WarehouseId, int ItemVariantId, int? LotId, decimal QtyAllocated, decimal QtyReserved, decimal QtyWaiting, ReservationStatus Status, string Trigger)
    : IntegrationEvent;

/// <summary>O rezervare care expira curand (S5 3.2): cat e blocat, cat asteapta si cand expira.</summary>
public sealed record ReservationExpiryLine(long ReservationId, string SourceModule, string SourceDocumentType, long SourceDocumentId, long SourceLineId,
    int WarehouseId, int ItemVariantId, decimal QtyReserved, decimal QtyWaiting, DateTime ExpiresAt);

/// <summary>
/// Rezervarile care expira in urmatoarele ReservationWarnDays zile (02.05, S5 3.2; jobul orar), o singura data pe rezervare. Consumatori: Vanzari
/// (notifica agentul comenzii, care o poate prelungi), Notificari.
/// </summary>
public sealed record RezervariAproapeDeExpirare(IReadOnlyList<ReservationExpiryLine> Reservations) : IntegrationEvent;

/// <summary>
/// Preluarea unei rezervari pentru alta comanda (02.05, S5 3.5; decizia 5): rezervarea sursa (care trece in asteptare pentru cantitatea pierduta),
/// destinatia, cine a preluat si de ce. Consumatori: Vanzari (notifica agentul comenzii sursa), Notificari.
/// </summary>
public sealed record RezervarePreluata(long SourceReservationId, string SourceModule, string SourceDocumentType, long SourceDocumentId, long SourceLineId,
    long TargetReservationId, string TargetModule, string TargetDocumentType, long TargetDocumentId, int WarehouseId, int ItemVariantId, decimal Qty,
    int TakenByUserId, string TakenByName, string Reason) : IntegrationEvent;

/// <summary>Felul unui flux al disponibilului proiectat (S5 3.4).</summary>
public enum ProjectedFlowKind : byte
{
    Transit = 1,
    WaitingRequest = 2,
    TentativeReservation = 3,
    PurchaseOrder = 4,
    SalesOrder = 5,
    ProductionOrder = 6,
    Other = 7,
}

/// <summary>O intrare sau iesire asteptata la o data, cu documentul ei; IsFlagged marcheaza in ecran (de exemplu comanda cu CreditHold).</summary>
public sealed record ProjectedFlow(DateOnly Date, decimal Incoming, decimal Outgoing, ProjectedFlowKind Kind, string? Reference, bool IsFlagged);

/// <summary>
/// Sursa de fluxuri externe a disponibilului proiectat (S5 3.4): implementata de modulele de deasupra Stocurilor (Achizitii prin
/// IPurchaseOrderSupply: comenzile la furnizor confirmate; Vanzari prin ISalesOrderDemand: cererea deschisa nerezervata inca ferm; Productie:
/// ordinele lansate), inregistrata in DI ca implementare a acestei interfete. Partea deja rezervata ferm nu se intoarce a doua oara.
/// </summary>
public interface IProjectedFlowSource
{
    Task<IReadOnlyList<ProjectedFlow>> GetFlowsAsync(int companyId, int warehouseId, int? depotId, int itemVariantId, DateOnly from, DateOnly to,
        CancellationToken ct);
}

/// <summary>Disponibilul unui SKU pe o gestiune publica.</summary>
public sealed record WarehouseAvailability(int WarehouseId, decimal Available);

/// <summary>
/// Disponibilul unui SKU s-a schimbat pe gestiunile care il publica (02.05, S5 5.1; grupat la 5 minute, doar la schimbare). Consumatori:
/// e-commerce, portalul B2B, POS (OUG 34/2014: disponibilul afisat trebuie sa fie real).
/// </summary>
public sealed record DisponibilModificat(int ItemVariantId, IReadOnlyList<WarehouseAvailability> Warehouses) : IntegrationEvent;
