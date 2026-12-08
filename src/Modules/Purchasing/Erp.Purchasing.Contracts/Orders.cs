using Erp.Core.Contracts;

namespace Erp.Purchasing.Contracts;

// Contractele comenzii la furnizor (02.04, A3 6). Evenimentele de confirmare, modificare si inchidere (A3.2) si IPurchaseCommitments (A3.3).

/// <summary>Starile comenzii (A3 3.2); „partial primita”, „intarziata” si „neconfirmata de X zile” sunt calculate, nu stari.</summary>
public enum PurchaseOrderStatus : byte
{
    Draft = 1,
    PendingApproval = 2,
    Confirmed = 3,
    Closed = 4,
    Approved = 5,
    Sent = 6,
    Cancelled = 9,
}

/// <summary>Starea confirmarii pe o linie (A3 3.3).</summary>
public enum OrderLineConfirmation : byte
{
    None = 0,
    AsOrdered = 1,
    AcceptedWithDifferences = 2,
    DifferencesPending = 3,
}

/// <summary>Sursa pretului unei linii de comanda (A3 3.3); 1 Contract e rezervat (decizia 11).</summary>
public enum OrderPriceSource : byte
{
    Contract = 1,
    PriceList = 2,
    LastPrice = 3,
    Quotation = 4,
    Manual = 5,
}

/// <summary>Cine aproba un nivel (A2 3.2): un rol din firma, utilizatori anume sau responsabilul centrului de cost al documentului.</summary>
public enum ApproverKind : byte
{
    Role = 1,
    Users = 2,
    CostCenterResponsible = 3,
}

/// <summary>Decizia unui aprobator (A2 3.2).</summary>
public enum ApprovalDecision : byte
{
    Approved = 1,
    Returned = 2,
    Rejected = 3,
}

/// <summary>Un nivel al planului de aprobare; UserIds e completata la regulile cu utilizatori anume.</summary>
public sealed record ApprovalStep(byte Level, ApproverKind Kind, int? RoleId, IReadOnlyList<int> UserIds, byte MinApprovers);

public sealed record ApprovalPlan(byte RequiredLevel, decimal BasisValueRon, IReadOnlyList<ApprovalStep> Steps);

/// <summary>Un document care asteapta decizia unui utilizator (ecranul „De rezolvat”).</summary>
public sealed record PendingApprovalDto(string DocumentType, long DocumentId, string Number, int AuthorUserId, decimal ValueRon, byte Level, DateTime SubmittedAt,
    bool IsSubstitute);

/// <summary>Folosit de A2 (referate) si A3 (comenzi); expus pentru ecranul comun „De rezolvat” (A2 6).</summary>
public interface IPurchaseApprovalService
{
    Task<ApprovalPlan> PlanAsync(int companyId, string documentType, long documentId, CancellationToken ct);

    Task<IReadOnlyList<PendingApprovalDto>> ListPendingForUserAsync(int companyId, int userId, CancellationToken ct);
}

/// <summary>
/// Un rand de „de primit” pe o livrare cu rest (A1 6, A3 3.3), in UM de baza. IsConfirmed = 1: cantitatea confirmata de furnizor, la data confirmata
/// (singura pe care o foloseste disponibilul proiectat S5); IsConfirmed = 0: cantitatea neconfirmata, la data ceruta (o foloseste si necesarul din A2).
/// </summary>
public sealed record PurchaseSupplyRow(long PurchaseOrderId, string Number, int PartnerId, int ItemVariantId, int? WarehouseId, decimal OpenQtyBase, DateOnly ExpectedDate,
    bool IsConfirmed);

/// <summary>Citit de Stocuri S5 (disponibilul proiectat) si de MRP: ce e inca de primit pe comenzi.</summary>
public interface IPurchaseOrderSupply
{
    Task<IReadOnlyList<PurchaseSupplyRow>> GetOpenSupplyAsync(int companyId, IReadOnlyCollection<int> itemVariantIds, int? warehouseId, CancellationToken ct);
}

/// <summary>O livrare a unei linii din comanda emisa (data ceruta si cantitatea in UM a liniei).</summary>
public sealed record OrderEventSchedule(DateOnly RequestedDate, decimal Qty);

/// <summary>O linie din comanda emisa: varianta, cantitatea de baza si livrarile cu date.</summary>
public sealed record OrderEventLine(int ItemVariantId, decimal QtyBase, IReadOnlyList<OrderEventSchedule> Schedules);

/// <summary>
/// Prima trimitere a comenzii catre furnizor (A3 5.1). Consumatori: A2 (notifica solicitantii), MRP, Finante F5 (angajamente), Raportare.
/// Reviziile trimise vor publica ComandaFurnizorModificata (A3.2).
/// </summary>
public sealed record ComandaFurnizorEmisa(long OrderId, string Number, int PartnerId, string CurrencyCode, decimal NetAmount, decimal NetAmountRon, int? DeliveryWarehouseId,
    IReadOnlyList<OrderEventLine> Lines) : IntegrationEvent;

/// <summary>O livrare din confirmare: ce s-a comandat, ce a confirmat furnizorul si daca difera (A3 5.1). Date si cantitati goale = neconfirmata.</summary>
public sealed record OrderConfirmedLine(int ItemVariantId, DateOnly RequestedDate, decimal OrderedQty, decimal? ConfirmedQty, DateOnly? ConfirmedDate, bool HasDifference);

/// <summary>Confirmarea furnizorului a fost salvata (A3 5.1). Consumatori: MRP, Vanzari (termene promise clientilor din proiectat), Raportare (A7).</summary>
public sealed record ComandaFurnizorConfirmata(long OrderId, string Number, int PartnerId, IReadOnlyList<OrderConfirmedLine> Lines) : IntegrationEvent;

/// <summary>O revizie a fost trimisa furnizorului (A3 5.1). Consumatori: MRP, Finante F5, Raportare.</summary>
public sealed record ComandaFurnizorModificata(long OrderId, string Number, short Revision, decimal NetAmountRonBefore, decimal NetAmountRonAfter,
    IReadOnlyList<OrderEventLine> Lines) : IntegrationEvent;

/// <summary>Cantitatea ramasa a unei linii in momentul inchiderii sau anularii (UM de baza).</summary>
public sealed record OrderClosedLine(int ItemVariantId, decimal ClosedQtyBase);

/// <summary>Comanda s-a inchis sau a fost anulata (A3 5.1): Reason 1 primita integral, 2 rest inchis, 3 anulata. Consumatori: MRP, Finante F5, Raportare.</summary>
public sealed record ComandaFurnizorInchisa(long OrderId, string Number, byte Reason, IReadOnlyList<OrderClosedLine> Lines) : IntegrationEvent;

/// <summary>
/// Un angajament la furnizor pentru prognoza F5 (A3 4.8): valoarea comandata si inca nefacturata, cu TVA, in moneda comenzii si in lei (cursul comenzii),
/// la data estimata a platii. IsAdvance = partea de avans (data comenzii); IsConfirmed = 0 pentru comenzile trimise si neconfirmate.
/// </summary>
public sealed record PurchaseCommitmentRow(long OrderId, string Number, int PartnerId, string CurrencyCode, decimal AmountWithVat, decimal AmountWithVatRon,
    DateOnly ExpectedPaymentDate, bool IsAdvance, bool IsConfirmed);

/// <summary>
/// Citit de Finante F5 (prognoza de trezorerie). Intoarce platile viitoare pana la <c>to</c>; cele cu data dinaintea lui <c>from</c> sunt restante si se intorc
/// ca atare (apelantul le aduce la ziua de pornire). Odata facturata, suma trece in partidele F3 si dispare de aici (decizia 9).
/// </summary>
public interface IPurchaseCommitments
{
    Task<IReadOnlyList<PurchaseCommitmentRow>> GetOpenAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct);
}
