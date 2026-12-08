namespace Erp.Purchasing.Contracts;

// Rapoarte si trasabilitate (02.04 A7 6): jurnalul de exceptii aprobate, scris de A1–A6 in tranzactia documentului.

/// <summary>O exceptie aprobata (A7 3.5). DetailsJson e un JSON scurt (de exemplu pretul de lista si pretul aprobat).</summary>
public sealed record PurchaseExceptionDto(int CompanyId, string ExceptionCode, string DocType, long DocId, long? DocLineId, int? PartnerId, decimal? AmountRon,
    string? DetailsJson, int RequestedBy, int ApprovedBy, string Reason);

/// <summary>Scris de A1–A6, in tranzactia documentului care aproba exceptia; doar adaugare (53808 la modificare).</summary>
public interface IPurchaseExceptionWriter
{
    Task WriteAsync(PurchaseExceptionDto exception, CancellationToken ct);
}

/// <summary>Codurile exceptiilor (A7 3.5).</summary>
public static class PurchaseExceptionCodes
{
    public const string OrderPriceOverride = "ORDER_PRICE_OVERRIDE";
    public const string OrderRevisedAfterConfirmation = "ORDER_REVISED_AFTER_CONFIRMATION";
    public const string CustomsDutyDifferent = "CUSTOMS_DUTY_DIFFERENT";
    public const string ReceiptOverTolerance = "RECEIPT_OVER_TOLERANCE";
    public const string ReceiptDiscrepancyDecided = "RECEIPT_DISCREPANCY_DECIDED";
    public const string InvoiceDifferenceAccepted = "INVOICE_DIFFERENCE_ACCEPTED";
    public const string InvoiceWithoutOrderApproved = "INVOICE_WITHOUT_ORDER_APPROVED";
    public const string ReverseChargeKept = "REVERSE_CHARGE_KEPT";
    public const string SupplierUnblocked = "SUPPLIER_UNBLOCKED";
}

// Performanta furnizorilor (02.04 A7 3.2, 6).

public enum SupplierClass : byte
{
    A = 1,
    B = 2,
    C = 3,
    InsufficientData = 9,
}

/// <summary>Scorul unui furnizor pe o perioada, din sumele lunare (A7 3.2); procentele sunt null cand nota nu are date.</summary>
public sealed record SupplierScoreDto(int PartnerId, DateOnly From, DateOnly To, int Deliveries, decimal? OtdPct, decimal? InFullPct, decimal? OtifPct, decimal? QualityIssuePct,
    decimal? PriceDeviationPct, decimal? InvoiceMatchPct, decimal? RfqResponsePct, decimal? ActualLeadTimeDays, decimal? Score, SupplierClass Class);

/// <summary>Citit de A2 (compararea ofertelor), A3 (alegerea furnizorului), Raportare.</summary>
public interface ISupplierPerformanceReader
{
    Task<SupplierScoreDto?> GetScoreAsync(int companyId, int partnerId, DateOnly from, DateOnly to, CancellationToken ct);

    /// <summary>Ultimele 12 luni incheiate plus luna curenta.</summary>
    Task<IReadOnlyList<SupplierScoreDto>> GetScoresAsync(int companyId, IReadOnlyList<int> partnerIds, CancellationToken ct);
}

public sealed record PerformantaFurnizorScor(int PartnerId, decimal? Score, byte Class);

/// <summary>Dupa calculul de noapte (A7 5.1). Consumatori: A2 (compararea ofertelor), Raportare.</summary>
public sealed record PerformantaFurnizorCalculata(DateOnly Month, IReadOnlyList<PerformantaFurnizorScor> Scores) : Erp.Core.Contracts.IntegrationEvent;

/// <summary>Termenul real difera de cel declarat (A7 5.1). Consumatori: notificarile achizitorului.</summary>
public sealed record PropunereTermenLivrare(long ProposalId, int PartnerId, int? ItemVariantId, short DeclaredDays, decimal ActualDays) : Erp.Core.Contracts.IntegrationEvent;

/// <summary>Evaluarea unui furnizor a fost validata (A7 5.1). Consumatori: A1 (blocarea), Raportare, Calitate (viitor).</summary>
public sealed record EvaluareFurnizorValidata(long EvaluationId, int PartnerId, decimal? FinalScore, byte Class, byte Decision, DateOnly NextEvaluationDate)
    : Erp.Core.Contracts.IntegrationEvent;
