namespace Erp.Sales.Contracts;

// Contractele V3.2 (02.03, V3 3.4–3.6, 5.1, 6): comanda de la client, evenimentele ei si cererea deschisa citita de Stocuri, MRP si V4.

/// <summary>Starile comenzii (V3 3.5).</summary>
public enum SalesOrderStatus : byte
{
    Draft = 1,
    PendingApproval = 2,
    Confirmed = 3,
    Closed = 4,
    Cancelled = 9,
}

/// <summary>De ce are comanda semnul „credit” (V3 3.4): limita depasita, restanta peste prag sau ambele.</summary>
public enum CreditHoldReason : byte
{
    Limit = 1,
    Overdue = 2,
    Both = 3,
}

public sealed record SalesOrderEventSchedule(long ScheduleId, DateOnly RequestedDate, DateOnly? PromisedDate, decimal QtyBase);

public sealed record SalesOrderEventLine(long LineId, int ItemVariantId, int WarehouseId, decimal QtyBase, IReadOnlyList<SalesOrderEventSchedule> Schedules);

/// <summary>Comanda confirmata (V3 5.1), cu liniile si livrarile (data ceruta si promisa) si semnele. Consumatori: Stocuri, WMS, MRP, Raportare.</summary>
public sealed record ComandaVanzareConfirmata(long SalesOrderId, string Number, int PartnerId, int? DeliveryPointId, int WarehouseId,
    IReadOnlyList<SalesOrderEventLine> Lines, bool CreditHold, bool AdvanceHold) : Erp.Core.Contracts.IntegrationEvent;

/// <summary>Revizia comenzii confirmate, inchiderea sau redeschiderea unei linii, ridicarea unui semn (V3 5.1). Consumatori: Stocuri, WMS, MRP.</summary>
public sealed record ComandaVanzareModificata(long SalesOrderId, string Number, short Revision, string Change, IReadOnlyList<SalesOrderEventLine> Lines,
    bool CreditHold, bool AdvanceHold) : Erp.Core.Contracts.IntegrationEvent;

/// <summary>Comanda anulata (V3 5.1), cu liniile si motivul. Consumatori: Stocuri S5 (rezervarile ramase), WMS.</summary>
public sealed record ComandaVanzareAnulata(long SalesOrderId, string? Number, IReadOnlyList<long> LineIds, string ReasonCode) : Erp.Core.Contracts.IntegrationEvent;

/// <summary>Toate liniile comenzii livrate sau inchise (V3 5.1). Consumatori: Raportare.</summary>
public sealed record ComandaVanzareInchisa(long SalesOrderId, string Number, DateTime ClosedAt) : Erp.Core.Contracts.IntegrationEvent;

/// <summary>
/// Cererea deschisa pe o livrare a unei comenzi confirmate (V1 6, precizarea din V3): restul de livrat in UM de baza, data ceruta, daca livrarea e in
/// rezervarea ferma si semnul de credit.
/// </summary>
public sealed record SalesDemandRow(long SalesOrderId, string Number, long ScheduleId, int PartnerId, int ItemVariantId, int WarehouseId, decimal OpenQtyBase,
    DateOnly RequiredDate, bool IsReserved, bool IsOnCreditHold);

/// <summary>Cererea deschisa a comenzilor confirmate, citita de Stocuri S5 (disponibilul proiectat) si de MRP (V1 6).</summary>
public interface ISalesOrderDemand
{
    Task<IReadOnlyList<SalesDemandRow>> GetOpenDemandAsync(int companyId, IReadOnlyCollection<int> itemVariantIds, int? warehouseId, CancellationToken ct);
}

/// <summary>O livrare deschisa a unei comenzi confirmate, pentru dispozitia de livrare si aviz (V4) si ecranul „De livrat azi”.</summary>
public sealed record OpenOrderLineDto(long SalesOrderId, string Number, long LineId, long ScheduleId, int PartnerId, int? DeliveryPointId, int ItemVariantId,
    int UomId, decimal OpenQty, decimal OpenQtyBase, DateOnly RequestedDate, DateOnly? PromisedDate, int? MinShelfLifeDays, bool CreditHold, bool AdvanceHold,
    byte Priority);

/// <summary>Antetul comenzii, pentru documentele din aval.</summary>
public sealed record SalesOrderSummaryDto(long Id, int CompanyId, string? Number, SalesOrderStatus Status, int PartnerId, int? DeliveryPointId, int WarehouseId,
    string CurrencyCode, string? CustomerOrderRef, DateOnly? CustomerOrderDate, short PaymentTermDays, bool CreditHold, bool AdvanceHold, string? NoteToWarehouse);

/// <summary>Comenzile citite de V4 (dispozitia de livrare, avizul), WMS si ecranul „De livrat azi” (V3 6).</summary>
public interface ISalesOrderQueries
{
    Task<IReadOnlyList<OpenOrderLineDto>> GetOpenLinesAsync(int companyId, int warehouseId, DateOnly promisedUpTo, int? partnerId, bool includeOnHold,
        CancellationToken ct);

    Task<SalesOrderSummaryDto?> GetAsync(int companyId, long salesOrderId, CancellationToken ct);
}
