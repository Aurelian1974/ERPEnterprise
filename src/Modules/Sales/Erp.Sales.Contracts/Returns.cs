using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;

namespace Erp.Sales.Contracts;

/// <summary>Starea returului de la client (02.03, V6 3.1): Aprobat = autorizat; Verificat = toate liniile au decizie de calitate; Inchis = creditat.</summary>
public enum CustomerReturnStatus : byte
{
    Draft = 1,
    Approved = 2,
    Received = 3,
    Closed = 4,
    Verified = 5,
    Cancelled = 9,
}

/// <summary>Decizia de calitate pe o linie de retur (V6 3.2).</summary>
public enum ReturnDisposition : byte
{
    Restock = 1,
    Scrap = 2,
    ReturnToSupplier = 3,
    Repair = 4,
    Pending = 5,
}

/// <summary>Felul notei de credit (V6 3.3): storno integral sau partial, retur, diferenta de pret, rabat pe rulaj, bonus pe valoare, garantie SGR.</summary>
public enum SalesCreditKind : byte
{
    FullReversal = 1,
    PartialReversal = 2,
    Return = 3,
    PriceDifference = 4,
    Rebate = 5,
    ValueDiscount = 6,
    Deposit = 7,
}

/// <summary>Starea aprobarii unei note de credit (V6 3.8); fara valoare = nota nu cere aprobare.</summary>
public enum SalesCreditApprovalStatus : byte
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
}

/// <summary>O linie primita la retur: linia de aviz, cantitatea de baza, partea nefacturata a avizului (nu se crediteaza) si costul intrarii.</summary>
public sealed record ReturnEventLine(long LineId, long? DeliveryNoteLineId, int ItemVariantId, decimal QtyBase, decimal UninvoicedQtyBase, decimal CostAmountRon);

/// <summary>
/// Returul receptionat in gestiunea de retur (02.03, V6 3.2, 5.1). Blocul de contare priveste doar partea nefacturata a avizului („707 + 4428 = 418”, modelul
/// AvizStornat din C2); partea facturata o conteaza nota de credit. Consumatori: C2, Calitate, CRM, Raportare.
/// </summary>
public sealed record ReturClientReceptionat(long ReturnId, string Number, int PartnerId, int WarehouseId, long? DeliveryNoteId, DateOnly DocDate,
    IReadOnlyList<ReturnEventLine> Lines) : IntegrationEvent, IAccountable
{
    public AccountingPayload? Accounting { get; init; }
}

/// <summary>Decizia de calitate pe o linie de retur (V6 3.2, 5.1). Consumatori: Achizitii A4 (returul la furnizor), Calitate, Service.</summary>
public sealed record ReturClientDecizie(long ReturnId, string Number, int PartnerId, long LineId, int ItemVariantId, ReturnDisposition Disposition,
    decimal QtyBase, int WarehouseId) : IntegrationEvent;

/// <summary>O linie de retur cu decizia „retur la furnizor”, pentru propunerea de retur din Achizitii A4: marfa sta in gestiunea de retur, pe lot.</summary>
public sealed record PendingSupplierReturnDto(long ReturnLineId, long ReturnId, string ReturnNumber, int CustomerId, int WarehouseId, int ItemVariantId,
    int? LotId, decimal QtyBase, decimal? UnitCostRon, int ReasonId, DateTime? DispositionAt);

/// <summary>Citirea retururilor de catre alte module (V6 6).</summary>
public interface ICustomerReturnQueries
{
    Task<IReadOnlyList<PendingSupplierReturnDto>> GetPendingSupplierReturnsAsync(int companyId, CancellationToken ct);
}
