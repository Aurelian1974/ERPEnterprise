using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;

namespace Erp.Purchasing.Contracts;

// Contractele recepției (02.04, A4 6): avizul furnizorului, NIR-ul, „recepționat și nefacturat” (contul 408). Returul la furnizor și diferențele
// cu PV-ul vin cu A4.2–A4.3.

/// <summary>Starea NIR-ului (A4 3.7): „parțial facturat” și „returnat parțial” se calculează din legături, nu sunt stări.</summary>
public enum GoodsReceiptStatus : byte
{
    Draft = 1,
    Counting = 2,
    Validated = 3,
    Reversed = 4,
    Cancelled = 9,
}

/// <summary>Starea avizului furnizorului (A4 3.1).</summary>
public enum DeliveryNoteStatus : byte
{
    Arrived = 1,
    InReceipt = 2,
    Received = 3,
    Cancelled = 9,
}

/// <summary>Documentul furnizorului pe care se face NIR-ul (A4 3.2).</summary>
public enum SupplierDocKind : byte
{
    DeliveryNote = 1,
    Invoice = 2,
    None = 3,
}

/// <summary>Tipul diferenței de recepție (A4 3.4).</summary>
public enum DiscrepancyKind : byte
{
    Shortage = 1,
    Surplus = 2,
    Damaged = 3,
    WrongItem = 4,
    ShortShelfLife = 5,
}

/// <summary>Decizia asupra unei diferențe (A4 3.4): „reclamat” se aplică doar lipsei și cere furnizorului completarea sau nota de credit.</summary>
public enum DiscrepancyDecision : byte
{
    Accepted = 1,
    Refused = 2,
    Claimed = 3,
}

/// <summary>Rolul în comisia de recepție și pe procesul-verbal (A4 3.4): președinte, membru, delegat extern (transportator sau furnizor).</summary>
public enum CommitteeRole : byte
{
    Chairperson = 1,
    Member = 2,
    External = 3,
}

public sealed record GoodsReceiptSummaryDto(long Id, string? Number, int PartnerId, int WarehouseId, DateOnly ReceiptDate, GoodsReceiptStatus Status, string CurrencyCode,
    decimal NetAmount, decimal NetAmountRon, decimal InvoicedPct, bool HasDiscrepancies);

/// <summary>O linie de NIR pentru factură (A4 6): cantitatea acceptată, prețul, costul în lei, linia de comandă din spate și mișcările de stoc ale rândurilor de urmărire.</summary>
public sealed record GoodsReceiptLineForInvoiceDto(long LineId, int ItemVariantId, int UomId, decimal AcceptedQty, decimal UnitPrice, decimal DiscountPct, int VatRateId,
    decimal UnitCostRon, long? SourceOrderLineId, IReadOnlyList<long> StockMovementIds);

/// <summary>Citit de A5 (factura din NIR-uri, potrivirea comandă–NIR–factură) și de A6 (repartizarea costurilor de achiziție).</summary>
public interface IGoodsReceiptReader
{
    Task<GoodsReceiptSummaryDto?> GetAsync(long receiptId, CancellationToken ct);

    Task<IReadOnlyList<GoodsReceiptLineForInvoiceDto>> GetLinesForInvoiceAsync(long receiptId, CancellationToken ct);
}

/// <summary>
/// Un NIR nefacturat (cu plus) sau, la A5, o factură nerecepționată (cu minus), pe furnizor (A4 4.7, 6): valorile în lei fără TVA și TVA-ul, pentru partea
/// încă nefacturată.
/// </summary>
public sealed record ReceivedNotInvoicedRow(int PartnerId, long DocumentId, string DocumentType, string Number, DateOnly Date, decimal NetAmountRon, decimal VatAmountRon);

/// <summary>Citit de C3 (concordanța contului 408); implementat și ca ISubledgerBalanceProvider cu rolul GoodsReceivedNotInvoiced.</summary>
public interface IReceivedNotInvoiced
{
    Task<IReadOnlyList<ReceivedNotInvoicedRow>> GetAsync(int companyId, DateOnly asOf, CancellationToken ct);
}

/// <summary>O linie a avizului în evenimentul de înregistrare: varianta și cantitatea de bază.</summary>
public sealed record DeliveryNoteEventLine(int ItemVariantId, decimal QtyBase);

/// <summary>Avizul furnizorului a fost înregistrat (A4 5.1). Consumatori: A3 (livrarea „sosită”), WMS (de recepționat).</summary>
public sealed record AvizFurnizorInregistrat(long DeliveryNoteId, int PartnerId, int WarehouseId, string SupplierDocNo, DateTime ArrivedAt, IReadOnlyList<DeliveryNoteEventLine> Lines)
    : IntegrationEvent;

/// <summary>O linie validată a NIR-ului în eveniment: cantitățile, prețul și costul în lei, loturile (A4 5.1).</summary>
public sealed record ReceiptEventLine(int ItemVariantId, decimal AcceptedQtyBase, decimal RefusedQtyBase, decimal UnitPrice, decimal UnitCostRon, decimal NetAmountRon,
    decimal VatAmountRon, IReadOnlyList<string> Lots);

/// <summary>O legătură a NIR-ului cu un document sursă (comandă sau aviz), în eveniment.</summary>
public sealed record ReceiptEventSource(string SourceDocumentType, long SourceDocumentId);

/// <summary>
/// NIR-ul a fost validat (A4 5.1). Consumatori: A3 (închidere, livrări), A2 (notificarea solicitanților), A5 (de facturat), A7, Finanțe C2 (blocul Accounting: TVA-ul
/// neexigibil „4428 = 408” pe cantitatea nefacturată; mișcarea de stoc își trimite singură „371 = 408”), Raportare.
/// </summary>
public sealed record ReceptieNIRValidata(long ReceiptId, string Number, int PartnerId, int WarehouseId, DateOnly ReceiptDate, string CurrencyCode, decimal ExchangeRate,
    IReadOnlyList<ReceiptEventLine> Lines, IReadOnlyList<ReceiptEventSource> Sources) : IntegrationEvent, IAccountable
{
    public AccountingPayload? Accounting { get; init; }
}

/// <summary>
/// NIR-ul a fost stornat, integral sau pe linii (A4 5.1, 4.10): <paramref name="Lines"/> sunt liniile stornate, cu cantitățile și valorile pozitive; blocul Accounting are
/// semnul opus al celui din ReceptieNIRValidata. Consumatori: A3 (redeschiderea comenzii), A5, Finanțe C2.
/// </summary>
public sealed record ReceptieNIRStornata(long ReceiptId, long ReversalReceiptId, string ReversalNumber, int PartnerId, int WarehouseId, DateOnly ReversalDate, bool FullyReversed,
    IReadOnlyList<ReceiptEventLine> Lines) : IntegrationEvent, IAccountable
{
    public AccountingPayload? Accounting { get; init; }
}

/// <summary>
/// TvaReceptieNefacturata v1 (A4 5.1; R218): marfa facturată înaintea recepției (NIR-ul făcut din factură) redevine nefacturată când factura e stornată intern, deci
/// TVA-ul liniilor NIR-ului trece pe neexigibil, „4428 = 408” (componenta Vat, cum l-ar fi pus NIR-ul). Stornarea acelui NIR îl scoate, cu suma cu minus. La nota de
/// credit „se refacturează” TVA-ul îl duce nota. Consumator: C2.
/// </summary>
public sealed record TvaReceptieNefacturata(long ReceiptId, string ReceiptNumber, int PartnerId, DateOnly AccountingDate) : IntegrationEvent, IAccountable
{
    public const string DocumentType = "Purchasing.ReceiptVat";

    public AccountingPayload? Accounting { get; init; }
}

/// <summary>Codurile API ale recepției (A4 7), pentru clienții API.</summary>
public static class PurchaseReceiptErrorCodes
{
    public const string ReceiptNotEditable = "PURCH_RECEIPT_NOT_EDITABLE";
    public const string ReceiptWarehouseInvalid = "PURCH_RECEIPT_WAREHOUSE_INVALID";
    public const string ReceiptOverTolerance = "PURCH_RECEIPT_OVER_TOLERANCE";
    public const string ReceiptTrackingIncomplete = "PURCH_RECEIPT_TRACKING_INCOMPLETE";
    public const string ReceiptCountNotFinished = "PURCH_RECEIPT_COUNT_NOT_FINISHED";
    public const string ReceiptDiscrepancyUndecided = "PURCH_RECEIPT_DISCREPANCY_UNDECIDED";
    public const string ReceiptCommitteeRequired = "PURCH_RECEIPT_COMMITTEE_REQUIRED";
    public const string ReceiptShelfLifeShort = "PURCH_RECEIPT_SHELF_LIFE_SHORT";
    public const string ReceiptExchangeRateMissing = "PURCH_RECEIPT_EXCHANGE_RATE_MISSING";
    public const string ReceiptServiceNotAllowed = "PURCH_RECEIPT_SERVICE_NOT_ALLOWED";
    public const string ReceiptDateInvalid = "PURCH_RECEIPT_DATE_INVALID";
    public const string DeliveryNoteDuplicate = "PURCH_DELIVERY_NOTE_DUPLICATE";
    public const string DeliveryNoteHasReceipt = "PURCH_DELIVERY_NOTE_HAS_RECEIPT";
    public const string ReceiptMixedSources = "PURCH_RECEIPT_MIXED_SOURCES";
    public const string ReceiptReversalInvoiced = "PURCH_RECEIPT_REVERSAL_INVOICED";
    public const string ReceiptReversalReturned = "PURCH_RECEIPT_REVERSAL_RETURNED";
}
