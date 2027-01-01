using System.Globalization;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Import;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Invoices;

// Factura de furnizor (02.04, A5 3.2–3.4, 4.2, 4.3, 4.7, 4.8; pasul A5.1): din NIR-uri (FF-NIR), din comandă (FF-CF) sau fără sursă (FF-MAN).

/// <summary>Felul documentului (A5 3.2): factură, factură de avans, notă de credit / storno.</summary>
public enum SupplierInvoiceKind : byte
{
    Invoice = 1,
    Advance = 2,
    CreditNote = 3,
}

/// <summary>
/// Motivul notei de credit din factură (FS-FF) pe linii venite din NIR (A5 4.11, R210): „facturat în plus” creditează cantitatea facturată peste cea recepționată și
/// nu atinge legăturile; „se refacturează” creditează linii întregi și, la validare, eliberează NIR-ul pentru o factură nouă. „Reducere de preț” (R212) scade
/// valoarea unor linii de marfă facturate și recepționate, fără cantitate, și corectează costul mărfii.
/// </summary>
public enum CreditNoteReason : byte
{
    OverInvoiced = 1,
    ToBeReinvoiced = 2,
    PriceRebate = 3,
}

/// <summary>Starea facturii (A5 3.4).</summary>
public enum SupplierInvoiceStatus : byte
{
    Draft = 1,
    InApproval = 2,
    Validated = 3,
    Reversed = 4,
    Cancelled = 9,
}

/// <summary>Felul liniei (A5 regula 3).</summary>
public enum InvoiceLineKind : byte
{
    Goods = 1,
    Service = 2,
    LandedCost = 3,
    AdvanceSettlement = 4,
    Deposit = 5,

    /// <summary>Taxele vamale refacturate de comisionar (A6 4.3, decizia 6): fără TVA, „446 = 401”, nu intră în costul mărfii.</summary>
    CustomsReinvoice = 6,
}

public sealed record SupplierInvoiceRow(long Id, SupplierInvoiceKind DocKind, string? Number, string SupplierDocNo, int PartnerId, string PartnerName, DateOnly DocumentDate,
    DateOnly AccountingDate, SupplierInvoiceStatus Status, string CurrencyCode, decimal NetAmount, decimal TotalAmount, decimal TotalAmountRon, byte MatchStatus,
    byte ApprovalStatus, byte? PaymentBlockReason, byte EInvoiceStatus, string TransactionCode, byte[] RowVersion);

public sealed record SupplierInvoiceHeaderDto(long Id, SupplierInvoiceKind DocKind, string? Number, int TransactionTypeId, string TransactionCode, TransactionMode TransactionMode,
    string Behavior, int PartnerId, string PartnerName, string SupplierDocNo, DateOnly DocumentDate, DateOnly? ReceivedDate, DateOnly AccountingDate, string CurrencyCode,
    decimal ExchangeRate, DateOnly? ExchangeRateDate, bool IsVatOnCollection, bool IsReverseCharge, byte EInvoiceStatus, string? EInvoiceIndexNo, long? ReversedInvoiceId,
    bool IsInternalReversal, byte MatchStatus, byte ApprovalStatus, byte? PaymentBlockReason, SupplierInvoiceStatus Status, decimal NetAmount, decimal VatAmount,
    decimal TotalAmount, decimal NetAmountRon, decimal VatAmountRon, decimal TotalAmountRon, decimal? SupplierTotalAmount, int? CostCenterId, int? ProjectId,
    int? WarehouseId, long? ReceiptId, string? Notes, DateTime? ValidatedAt, byte[] RowVersion, byte? RequiredApprovalLevel = null, byte? CurrentApprovalLevel = null, int CreatedBy = 0, int? SubmittedBy = null,
    CreditNoteReason? CreditReason = null);

public sealed record SupplierInvoiceLineDto(long Id, short LineNumber, InvoiceLineKind LineKind, int ItemVariantId, string VariantCode, string VariantName, int ItemId,
    bool IsStockable, int UomId, string UomCode, decimal UomFactor, decimal Qty, decimal QtyBase, decimal UnitPrice, decimal DiscountPct, decimal NetAmount,
    decimal NetAmountRon, int VatRateId, string VatRateCode, decimal VatPercent, string VatOperationType, decimal DeductiblePct, decimal VatAmount, decimal VatAmountRon,
    decimal ReceiptVatAmountRon, int? CostCenterId, int? ProjectId, string? SourceDocumentType, long? SourceDocumentId, long? SourceLineId, string? SourceNumber, string? Notes,
    long? AdvanceInvoiceId = null, byte NonStockAssetKind = 0, string? AssetReleaseReason = null, decimal ReceiptNetAmountRon = 0m, decimal? CostAdjustmentRon = null,
    int? GoodsWarehouseId = null, bool IsReceivedAfter = false, string? CostCenterCode = null, string? ProjectCode = null);

public sealed record InvoiceVatDto(int VatRateId, string VatRateCode, decimal VatPercent, string VatOperationType, decimal BaseAmount, decimal VatCalculated, decimal? VatDocument,
    decimal VatAmount);

public sealed record InvoiceScheduleDto(short Seq, DateOnly DueDate, decimal Amount);

/// <summary>Repartizarea unei linii pe centru de cost și proiect (A5 3.3), în procent sau sumă, cu valoarea în lei calculată.</summary>
public sealed record InvoiceSplitDto(long LineId, int? CostCenterId, int? ProjectId, decimal? Pct, decimal? Amount, decimal AmountRon);

/// <summary>Potrivirea unei linii (A5 3.3, SupplierInvoiceMatch): sursele, prețurile, diferențele, rezultatul și decizia.</summary>
public sealed record InvoiceMatchDto(long Id, long LineId, long? OrderLineId, long? ReceiptLineId, decimal MatchedQty, decimal? OrderPrice, decimal? ReceiptPrice,
    decimal InvoicePrice, decimal QtyDiff, decimal PriceDiffAmountRon, InvoiceMatchResult Result, MatchDecision? Decision, string? Reason, int? DecidedBy, DateTime? DecidedAt,
    int? LandedCostId);

/// <summary>
/// Celălalt document al unei reduceri de preț (A5 4.11, R212): pe factură, nota care o reduce (fără cele anulate); pe nota de reducere, factura redusă. Legătura e pe
/// linia notei, nu în core.DocumentLink, deci „Drumul documentului” nu o arată. <c>NetAmount</c> = reducerea dintre ele, cu minus, fără TVA, în moneda lor.
/// </summary>
public sealed record RebateDocumentDto(long InvoiceId, SupplierInvoiceKind DocKind, string? Number, string SupplierDocNo, DateOnly DocumentDate, SupplierInvoiceStatus Status,
    decimal NetAmount);

public sealed record SupplierInvoiceDetail(SupplierInvoiceHeaderDto Header, IReadOnlyList<SupplierInvoiceLineDto> Lines, IReadOnlyList<InvoiceVatDto> Vat,
    IReadOnlyList<InvoiceScheduleDto> Schedule, IReadOnlyList<InvoiceSplitDto>? Splits = null, IReadOnlyList<InvoiceMatchDto>? Matches = null,
    IReadOnlyList<RebateDocumentDto>? RebateDocuments = null);

public sealed record SupplierInvoiceSaved(long Id, byte[] RowVersion, IReadOnlyList<string> Warnings);

/// <summary>Rezultatul validării; ReceiptId și ReceiptNumber = NIR-ul creat și validat odată cu factura (FF-REC).</summary>
public sealed record SupplierInvoiceValidated(long Id, string Number, decimal TotalAmountRon, byte? PaymentBlockReason, IReadOnlyList<string> Warnings, byte[] RowVersion,
    long? ReceiptId = null, string? ReceiptNumber = null);

// ---------- Accesul la date ----------

public sealed record InvoiceLineSave(short LineNumber, InvoiceLineKind LineKind, int ItemVariantId, int UomId, decimal UomFactor, decimal Qty, decimal QtyBase, decimal UnitPrice,
    decimal DiscountPct, decimal NetAmount, decimal NetAmountRon, int VatRateId, string VatOperationType, decimal DeductiblePct, decimal VatAmount, decimal VatAmountRon,
    decimal ReceiptVatAmountRon, int? CostCenterId, int? ProjectId, string? SourceDocumentType, long? SourceDocumentId, long? SourceLineId, string? Notes,
    long? AdvanceInvoiceId = null, byte NonStockAssetKind = 0, decimal ReceiptNetAmountRon = 0m);

public sealed record InvoiceVatSave(int VatRateId, string VatOperationType, decimal BaseAmount, decimal VatCalculated, decimal? VatDocument, decimal VatAmount);

public sealed record InvoiceScheduleSave(short Seq, DateOnly DueDate, decimal Amount);

public sealed record InvoiceSplitSave(short LineNumber, int? CostCenterId, int? ProjectId, decimal? Pct, decimal? Amount, decimal AmountRon);

public sealed record InvoiceSave(long? Id, SupplierInvoiceKind DocKind, int TransactionTypeId, int PartnerId, string SupplierDocNo, DateOnly DocumentDate, DateOnly? ReceivedDate,
    DateOnly AccountingDate, string CurrencyCode, decimal ExchangeRate, DateOnly? ExchangeRateDate, bool IsVatOnCollection, byte EInvoiceStatus, string? EInvoiceIndexNo,
    decimal? SupplierTotalAmount, int? CostCenterId, int? ProjectId, int? WarehouseId, long? ReversedInvoiceId, string? Notes, decimal NetAmount, decimal VatAmount,
    decimal NetAmountRon, decimal VatAmountRon, IReadOnlyList<InvoiceLineSave> Lines, IReadOnlyList<InvoiceVatSave> Vat, IReadOnlyList<InvoiceScheduleSave> Schedule,
    byte[]? RowVersion, IReadOnlyList<InvoiceSplitSave>? Splits = null, long? AdvanceOrderId = null, CreditNoteReason? CreditReason = null);

public sealed record InvoiceWritten(long Id, byte[] RowVersion, IReadOnlyDictionary<int, long> LineIds);

/// <summary>
/// O linie sursă a notei de credit, cu cantitățile ei în UM de bază (A5 4.11). Linia de factură: <c>QtyBase</c> facturat, <c>ReceiptLineId</c> linia de NIR din care
/// vine (null: fără NIR), <c>LinkedQtyBase</c> cantitatea legată activ de NIR, <c>CreditedQtyBase</c> creditat de alte note FS-FF validate, <c>ReceivedAfterQtyBase</c>
/// cantitatea recepționată după factură (factura sosită înaintea mărfii); pe marfa ei (linia de NIR din care vine sau cele făcute din ea): <c>ReturnedQtyBase</c>
/// returnat, <c>ReturnNumber</c> primul retur validat, <c>ReturnCreditedQtyBase</c> creditat de alte note FS-RT validate. Linia de retur: <c>QtyBase</c> cantitatea
/// liniei, <c>ReceivedQtyBase</c> recepționat pe linia de NIR, <c>LinkedQtyBase</c> facturat (legăturile active dintre linia de NIR și facturi), <c>ReturnedQtyBase</c>
/// returnat, <c>CreditedQtyBase</c> creditat de alte note FS-RT validate, <c>CreditQuotaQtyBase</c> cât se poate credita cu totul prin FS-RT pe linia de NIR
/// (purch.fn_ReturnCreditQuota), <c>InvoiceLineId</c> linia de factură din care s-a făcut NIR-ul (marfa facturată înainte), care vine și ea în listă. <c>RebateAmount</c>:
/// cât s-a redus deja din linia de factură prin note de reducere de preț validate, fără TVA, în moneda ei (R212). De la <c>NonStockAssetKind</c> la <c>DeductiblePct</c>:
/// felul, proiectul, centrul de cost și TVA-ul liniei de factură, luate întocmai de nota pe linia de imobilizare (R214); 0 și null pe linia de retur. Tot la factura
/// sosită înaintea mărfii (R218): <c>ReceivedAfterVatAmountRon</c> TVA-ul NIR-urilor validate făcute din linie, <c>LinkedQtyBase</c> cât din marfa lor, primit peste
/// linie, e facturat separat, <c>DraftReceiptDate</c> și <c>DraftReceiptBy</c> NIR-ul în ciornă făcut din linie, <c>HasCustoms</c> linia e pe o declarație vamală.
/// </summary>
public sealed record CreditSourceQty(string SourceDocumentType, long SourceLineId, long DocumentId, string? DocumentNumber, byte DocumentStatus, short LineNumber,
    decimal QtyBase, long? ReceiptLineId, decimal ReceivedQtyBase, decimal LinkedQtyBase, decimal CreditedQtyBase, decimal ReturnedQtyBase, decimal ReceiptVatAmountRon,
    decimal ReceiptNetAmountRon, decimal ReceivedAfterQtyBase, decimal UnitPrice, decimal DiscountPct, long? InvoiceLineId, decimal ReturnCreditedQtyBase, string? ReturnNumber,
    decimal CreditQuotaQtyBase = 0m, decimal RebateAmount = 0m, byte NonStockAssetKind = 0, int? ProjectId = null, int? CostCenterId = null, int VatRateId = 0,
    decimal VatPercent = 0m, string? VatOperationType = null, decimal DeductiblePct = 0m, decimal ReceivedAfterVatAmountRon = 0m, DateOnly? DraftReceiptDate = null,
    string? DraftReceiptBy = null, bool HasCustoms = false);

/// <summary>
/// O linie de NIR făcută dintr-o linie de factură (factura sosită înaintea mărfii; R218), cu data contabilă a NIR-ului, TVA-ul ei în lei, returnat și stornat.
/// </summary>
public sealed record InvoiceReceiptLink(long InvoiceLineId, long ReceiptId, string? ReceiptNumber, int PartnerId, DateOnly AccountingDate, long ReceiptLineId,
    decimal VatAmountRon, decimal ReturnedQtyBase, string? ReturnNumber, bool IsReversed);

/// <summary>
/// O linie a notei de credit, cum o judecă regulile (A5 4.11): sursa ei, cantitatea în UM de bază, prețul, reducerea și felul de imobilizare. <c>IsPart</c>: cantitatea scrisă
/// nu e toată linia facturii, chiar dacă rotunjită la zecimalele firmei dă cât ea (R219).
/// </summary>
public sealed record CreditNoteLine(string? SourceDocumentType, long? SourceLineId, decimal QtyBase, decimal UnitPrice, decimal DiscountPct, byte NonStockAssetKind,
    bool IsPart = false);

/// <summary>Factura care ține o linie de NIR: numărul intern (null la ciornă), al furnizorului, data, starea și cine a creat-o.</summary>
public sealed record ReceiptLineInvoice(long Id, string? Number, string SupplierDocNo, DateOnly DocumentDate, SupplierInvoiceStatus Status, string? CreatedByName);

/// <summary>O linie sursă aleasă în asistent: din NIR (cu TVA-ul pus de NIR pe 4428 pe unitatea de bază) sau din comandă.</summary>
public sealed record InvoiceSourceLine(string SourceDocumentType, long SourceDocumentId, long SourceLineId, decimal PickQtyBase, int ItemVariantId, int UomId, decimal UomFactor,
    decimal UnitPrice, decimal DiscountPct, int VatRateId, int? CostCenterId, int? ProjectId, int PartnerId, string CurrencyCode, decimal ExchangeRate, bool IsStockable,
    string? SourceNumber, decimal ReceiptVatPerBaseRon, bool AlreadyInvoicedAtReceipt, string? VatOperationType = null, decimal? DeductiblePct = null,
    byte? LineKind = null, byte NonStockAssetKind = 0, decimal ReceiptNetPerBaseRon = 0m);

/// <summary>Furnizorul facturii: țara și atributele fiscale din Nucleu, blocarea și termenul de plată din condițiile lui în firmă.</summary>
public sealed record InvoicePartnerData(int PartnerId, string CountryCode, bool IsEu, bool VatPayer, bool VatOnCollection, bool AnafInactive, bool IsActive, bool IsSupplier, bool IsBlocked,
    string? BlockReason, short? PaymentTermDays, string? TermsCurrencyCode);

public interface ISupplierInvoiceStore
{
    Task<IReadOnlyList<SupplierInvoiceRow>> ListAsync(int companyId, SupplierInvoiceStatus? status, int? partnerId, DateOnly? from, DateOnly? to, CancellationToken ct);

    /// <summary>O pagină a registrului de pe ecran (usp_SupplierInvoice_Register): starea, „blocate la plată” și căutarea se aplică înaintea paginării.</summary>
    Task<CostSourcePage<SupplierInvoiceRow>> RegisterAsync(int companyId, SupplierInvoiceStatus? status, bool blockedOnly, CostSourceSearch search, CancellationToken ct);

    Task<SupplierInvoiceDetail?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<IReadOnlyList<InvoiceSourceLine>> GetSourceLinesAsync(int companyId, IReadOnlyList<GenerationPick> picks, CancellationToken ct);

    /// <summary>
    /// Cantitățile după care se judecă nota de credit, pe liniile ei sursă (linii de factură sau de retur; usp_SupplierInvoice_CreditContext). La validare,
    /// documentele sursă sunt deja blocate (<see cref="IPurchaseDocumentLock"/>).
    /// </summary>
    Task<IReadOnlyList<CreditSourceQty>> GetCreditContextAsync(int companyId, IReadOnlyCollection<(string SourceDocumentType, long SourceLineId)> lines, long? excludeNoteId,
        CancellationToken ct);

    /// <summary>
    /// Liniile de NIR făcute din liniile de factură date (R218): cele legate activ sau, cu <paramref name="releasedByNoteId"/>, cele eliberate de nota aceea.
    /// </summary>
    Task<IReadOnlyList<InvoiceReceiptLink>> GetReceiptLinksAsync(int companyId, IReadOnlyCollection<long> invoiceLineIds, long? releasedByNoteId, CancellationToken ct);

    /// <summary>
    /// Alege, la validarea notei de credit, factura din care scade fiecare linie a ei și o păstrează pe linie (usp_SupplierInvoice_CreditedInvoices); liniile fără
    /// factură lipsesc din rezultat.
    /// </summary>
    Task<IReadOnlyDictionary<long, long>> SetCreditedInvoicesAsync(int companyId, long noteId, CancellationToken ct);

    /// <summary>
    /// Datele după care se judecă și se contabilizează reducerea de preț pe liniile de factură date, cu ce se cere pe fiecare, fără nota judecată
    /// (usp_SupplierInvoice_RebateContext; R212).
    /// </summary>
    Task<RebateContext> GetRebateContextAsync(int companyId, IReadOnlyCollection<RebateRequest> asked, long? excludeNoteId, CancellationToken ct);

    /// <summary>Corecția de cost făcută de fiecare linie a notei de reducere de preț, la validarea ei (R212).</summary>
    Task SetCostAdjustmentsAsync(int companyId, long noteId, IReadOnlyCollection<(long LineId, decimal AmountRon)> lines, CancellationToken ct);

    /// <summary>Facturile (ciorne sau validate) care țin azi liniile de NIR date, fără cele excluse (usp_SupplierInvoice_ReceiptLineInvoices).</summary>
    Task<IReadOnlyList<ReceiptLineInvoice>> GetReceiptLineInvoicesAsync(int companyId, IReadOnlyCollection<long> receiptLineIds, IReadOnlyCollection<long> excludeInvoiceIds,
        CancellationToken ct);

    Task<InvoicePartnerData?> GetPartnerAsync(int companyId, int partnerId, CancellationToken ct);

    /// <summary>
    /// Trasabilitatea (purch.usp_SupplierInvoice_SourcesValidated; R148, 23.12.2026): factura are linii și fiecare are ca sursă un document anterior validat acum
    /// (NIR validat, avans validat). Comanda nu e sursă validată (R203, 23.12.2026).
    /// </summary>
    Task<bool> AreSourcesValidatedAsync(int companyId, long invoiceId, CancellationToken ct);

    /// <summary>Procentele cotelor de TVA (Nucleu), după Id.</summary>
    Task<IReadOnlyDictionary<int, decimal>> GetVatPercentsAsync(IReadOnlyCollection<int> vatRateIds, CancellationToken ct);

    Task<InvoiceWritten> SaveAsync(int companyId, InvoiceSave save, int userId, CancellationToken ct);

    Task<byte[]> ValidateAsync(int companyId, long id, string number, DateOnly today, byte? paymentBlockReason, int userId, CancellationToken ct);

    /// <summary>NIR-ul creat la validarea facturii cu recepție (R313); întoarce versiunea nouă a facturii.</summary>
    Task<byte[]> SetReceiptAsync(int companyId, long id, long receiptId, int userId, CancellationToken ct);

    Task CancelAsync(int companyId, long id, int userId, CancellationToken ct);

    /// <summary>
    /// Datele potrivirii liniilor (A5 4.4): prețul net și cantitatea încă nefacturată a liniei NIR-ului (fără această factură), prețul comenzii; rândurile de urmărire ale
    /// liniilor NIR (țintele corecției CA).
    /// </summary>
    Task<MatchData> GetMatchDataAsync(int companyId, long invoiceId, CancellationToken ct);

    /// <summary>Responsabilii centrelor de cost (Nucleu, DimensionValue.ResponsibleUserId), după Id.</summary>
    Task<IReadOnlyDictionary<int, int?>> GetCostCenterResponsiblesAsync(IReadOnlyCollection<int> costCenterIds, CancellationToken ct);

    /// <summary>Rezultatele potrivirii unei ciorne (se înlocuiesc) sau ale validării, cu starea antetului; întoarce versiunea nouă a facturii.</summary>
    Task<byte[]> SaveMatchesAsync(int companyId, long invoiceId, IReadOnlyList<MatchOutcome> outcomes, InvoiceMatchStatus status, CancellationToken ct);

    /// <summary>Decizia pe o diferență a facturii validate; întoarce starea potrivirii recalculată.</summary>
    Task<InvoiceMatchStatus> DecideMatchAsync(int companyId, long invoiceId, long matchId, MatchDecision decision, string? reason, int? landedCostId, int userId,
        CancellationToken ct);

    Task SetPaymentBlockAsync(int companyId, long invoiceId, byte? reason, CancellationToken ct);

    /// <summary>Felul unei linii de serviciu pe factura în ciornă (A5 regula 3, A6 4.3); procedura verifică starea, felurile permise, TVA-ul și consumul.</summary>
    Task SetLineKindAsync(int companyId, long invoiceId, long lineId, InvoiceLineKind kind, int userId, CancellationToken ct);

    /// <summary>„Nu e imobilizare” (M2.4): linia de mijloc fix a facturii validate devine obișnuită, cu motivul; 53450 dacă nu mai e de preluat.</summary>
    Task ReleaseAssetLineAsync(int companyId, long invoiceId, long lineId, string reason, int userId, CancellationToken ct);

    /// <summary>Avansurile validate ale comenzilor din spatele facturii, încă neregularizate (A5 4.9), cu restul fără TVA (fără această factură).</summary>
    Task<IReadOnlyList<OpenAdvance>> GetOpenAdvancesAsync(int companyId, long invoiceId, CancellationToken ct);

    /// <summary>Stornarea internă (A5 4.11): documentul cu liniile, TVA-ul, scadențele și repartizările cu minus, validat cu numărul dat; factura sursă devine stornată.</summary>
    Task<long> ReverseAsync(int companyId, long id, string number, DateOnly accountingDate, string? reason, int userId, CancellationToken ct);

    /// <summary>
    /// Închide diferențele „notă de credit cerută” de pe liniile de factură creditate (decizia devine „corectat prin alt document”); întoarce starea potrivirii.
    /// </summary>
    Task<InvoiceMatchStatus> CloseCreditRequestsAsync(int companyId, long invoiceId, IReadOnlyCollection<long> lineIds, string reason, int userId, CancellationToken ct);

    /// <summary>Aprobarea facturii (A5 4.5, regulile din A2 3.2 pe tipul „SupplierInvoice”): 1 trimiterea, 2 decizia, 3 retragerea; întoarce starea aprobării.</summary>
    Task<byte> ApprovalAsync(int companyId, long invoiceId, byte action, byte? decision, string? comment, int userId, CancellationToken ct);
}

/// <summary>Un avans validat și încă neregularizat al comenzii (A5 4.9): factura de avans, linia ei și restul fără TVA, în moneda avansului.</summary>
public sealed record OpenAdvance(long AdvanceInvoiceId, string Number, int ItemVariantId, int UomId, int VatRateId, string VatOperationType, string CurrencyCode,
    decimal RemainingNet);

/// <summary>Datele potrivirii unei facturi: liniile și rândurile de urmărire ale NIR-urilor.</summary>
public sealed record MatchData(IReadOnlyList<MatchSourceData> Lines, IReadOnlyList<ReceiptTrackingRow> Tracking);

/// <summary>Un rând de urmărire al unei linii NIR (A4 3.3): ținta corecției CA, cu cantitatea lui de bază.</summary>
public sealed record ReceiptTrackingRow(long TrackingId, long ReceiptLineId, decimal QtyBase);

/// <summary>Datele potrivirii unei linii de factură.</summary>
public sealed record MatchSourceData(long LineId, long? ReceiptLineId, decimal? ReceiptNetUnitPrice, decimal? ReceiptOpenQtyBase, long? OrderLineId, decimal? OrderNetUnitPrice);

// ---------- Cereri ----------

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceView)]
public sealed record ListSupplierInvoices(SupplierInvoiceStatus? Status = null, int? PartnerId = null, DateOnly? From = null, DateOnly? To = null)
    : IQuery<IReadOnlyList<SupplierInvoiceRow>>;

/// <summary>Registrul facturilor de furnizor de pe ecran (A5 11, a5-05): o pagină, cele mai noi întâi, cu totalul pe filtru; căutare după număr, numărul furnizorului sau furnizor.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceView)]
public sealed record SearchSupplierInvoices(SupplierInvoiceStatus? Status = null, bool BlockedOnly = false, string? Search = null, int Skip = 0, int Take = CostSources.DefaultTake)
    : IQuery<CostSourcePage<SupplierInvoiceRow>>, ICostSourceQuery;

internal sealed class SearchSupplierInvoicesValidator : CostSourceValidator<SearchSupplierInvoices>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceView)]
public sealed record GetSupplierInvoice(long Id) : IQuery<SupplierInvoiceDetail>;

/// <summary>TVA-ul de pe documentul furnizorului, pe cotă și tip de operațiune (A5 4.7): înlocuiește TVA-ul calculat, în toleranță (53406).</summary>
public sealed record InvoiceVatInput(int VatRateId, string? VatOperationType, decimal VatDocument);

/// <summary>
/// Antetul facturii, comun generării și salvării: documentul furnizorului, datele, e-Factura, totalul de control și scadența. WarehouseId = gestiunea în care intră marfa,
/// numai pe factura cu recepție (FF-REC); la salvarea unei ciorne, lipsa ei o păstrează pe cea dinainte.
/// </summary>
public sealed record InvoiceHeaderInput(string SupplierDocNo, DateOnly DocumentDate, DateOnly? ReceivedDate, DateOnly? AccountingDate, byte? EInvoiceStatus,
    string? EInvoiceIndexNo, decimal? SupplierTotalAmount, DateOnly? DueDate, int? CostCenterId, int? ProjectId, string? Notes, CreditNoteReason? CreditReason = null,
    int? WarehouseId = null);

/// <summary>
/// Factura din NIR-uri (FF-NIR) sau din comandă (FF-CF): asistentul alege liniile și cantitățile (UM de bază); varianta, UM-ul, prețul, reducerea, cota și centrul de cost vin
/// din sursă (A5 4.2). Un singur furnizor și o singură monedă (53414). Legăturile INVOICE rămân în ciornă până la validare.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceEdit)]
[Audited("Purch.SupplierInvoice.Generate")]
public sealed record GenerateSupplierInvoice(int TransactionTypeId, IReadOnlyList<GenerationPick> Picks, InvoiceHeaderInput Header)
    : GenerateFromSourcesCommand<SupplierInvoiceSaved>(TransactionTypeId, Picks);

/// <summary>
/// O linie a facturii: existentă (Id, își păstrează sursa) sau nouă, fără sursă (doar pe o tranzacție cu linii manuale). Prețul, reducerea, cota și tipul de operațiune TVA
/// se corectează la ce scrie pe factura furnizorului; tipul TVA diferit de cel propus cere Purch.Invoice.EditVat (53418). Centrul de cost și proiectul: gol = cel salvat pe linie
/// sau, pe linia nouă, al facturii; 0 = fără pe linie (la contare le ia pe ale facturii, dacă antetul le are).
/// </summary>
public sealed record SupplierInvoiceLineInput(long? Id, int ItemVariantId, int? UomId, decimal Qty, decimal UnitPrice, decimal? DiscountPct, int? VatRateId,
    string? VatOperationType, decimal? DeductiblePct, int? CostCenterId, int? ProjectId, string? Notes, IReadOnlyList<InvoiceSplitInput>? Splits = null,
    byte? NonStockAssetKind = null);

/// <summary>O parte a repartizării unei linii (A5 4.6): centrul de cost și proiectul, în procent sau sumă (exact unul); Σ = 100% sau valoarea liniei (53408).</summary>
public sealed record InvoiceSplitInput(int? CostCenterId, int? ProjectId, decimal? Pct, decimal? Amount);

/// <summary>Salvează ciorna facturii (Id gol = factură nouă fără sursă, FF-MAN); liniile se înlocuiesc, cele din surse își păstrează legăturile INVOICE în ciornă.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceEdit)]
[Audited("Purch.SupplierInvoice.Save")]
public sealed record SaveSupplierInvoice(long? Id, int? TransactionTypeId, int PartnerId, string? CurrencyCode, InvoiceHeaderInput Header,
    IReadOnlyList<SupplierInvoiceLineInput> Lines, IReadOnlyList<InvoiceVatInput>? Vat, byte[]? RowVersion) : ICommand<SupplierInvoiceSaved>;

/// <summary>
/// Sumele facturii din formular, înainte de salvare (UI-05), cu aceleași reguli ca la salvare. Liniile sunt cele din <see cref="SaveSupplierInvoice"/>, în ordinea lor.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceEdit)]
public sealed record PreviewSupplierInvoice(long? Id, int PartnerId, string? CurrencyCode, DateOnly DocumentDate, IReadOnlyList<SupplierInvoiceLineInput> Lines,
    IReadOnlyList<InvoiceVatInput>? Vat) : IQuery<InvoicePreview>;

/// <summary>Valoarea unei linii e obiect, nu zecimală goală, ca să circule ca text (NET-25).</summary>
public sealed record InvoicePreviewLine(decimal NetAmount);

/// <summary>TVA-ul pe cotă și tip: baza, cel calculat și cel luat în calcul (al furnizorului, când e scris). Cu taxare inversă nu se datorează furnizorului.</summary>
public sealed record InvoicePreviewVat(int VatRateId, decimal VatPercent, string VatOperationType, decimal BaseAmount, decimal VatCalculated, decimal VatAmount, bool IsReverseCharge);

/// <summary><c>VatAmount</c> și <c>TotalAmount</c> = cele datorate furnizorului: TVA-ul cu taxare inversă nu intră în ele.</summary>
public sealed record InvoicePreview(IReadOnlyList<InvoicePreviewLine> Lines, IReadOnlyList<InvoicePreviewVat> Vat, string CurrencyCode, decimal NetAmount, decimal VatAmount,
    decimal TotalAmount);

/// <summary>
/// Validează factura într-o singură tranzacție (A5 4.8): verificările (furnizor, dublură, total de control, luna deschisă, e-Factura, comanda), numărul din seria FF, legăturile
/// INVOICE active și FacturaFurnizorValidata cu blocul contabil (4.10), din care F3 creează partida. Pe factura cu recepție (FF-REC, 4.3) se creează și se validează și NIR-ul
/// ei, cu loturile și data din <c>Receipt</c>.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceValidate)]
[Audited("Purch.SupplierInvoice.Validate")]
public sealed record ValidateSupplierInvoice(long Id, InvoiceReceiptInput? Receipt = null) : ICommand<SupplierInvoiceValidated>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceEdit)]
[Audited("Purch.SupplierInvoice.Cancel")]
public sealed record CancelSupplierInvoice(long Id) : ICommand<bool>;

/// <summary>
/// Decizia pe o diferență a facturii validate (A5 4.4, a5-02): acceptarea prețului creează documentul CA pe rândurile NIR-ului; acceptarea cantității trece surplusul pe
/// cheltuială (6xx = 408); nota de credit cerută ține factura blocată; „corectat prin alt document” închide diferența. Fără diferențe deschise, plata se deblochează.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceDecideDifferences)]
[Audited("Purch.SupplierInvoice.DecideDifference")]
public sealed record DecideInvoiceDifference(long InvoiceId, long MatchId, MatchDecision Decision, string? Reason) : ICommand<InvoiceMatchStatus>;

/// <summary>Trimite spre aprobare factura care o cere (A5 4.5): fără comandă peste InvoiceApprovalWithoutOrderAboveRon.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceEdit)]
[Audited("Purch.SupplierInvoice.Submit")]
public sealed record SubmitSupplierInvoice(long Id) : ICommand<byte>;

/// <summary>
/// Blocarea manuală a plății (motivul 4) sau deblocarea (A5 4.4); deblocarea cu diferențe nedecise sau cu nota de credit încă așteptată e refuzată (53415), iar factura în
/// aprobare rămâne blocată până la aprobare.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceDecideDifferences)]
[Audited("Purch.SupplierInvoice.PaymentBlock")]
public sealed record SetSupplierInvoicePaymentBlock(long Id, bool Blocked) : ICommand<byte?>;

/// <summary>
/// Felul liniei de serviciu pe factura în ciornă (A5 regula 3, A6 4.3): serviciu, cost de achiziție (repartizat pe NIR-uri, „408 = 401”) sau taxe vamale
/// refacturate de comisionar („446 = 401”, fără TVA). Refuzat pe marfă, avans sau garanție, pe un cost deja repartizat și pe o linie refacturată cu TVA (53667).
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceEdit)]
[Audited("Purch.SupplierInvoice.LineKind")]
public sealed record SetSupplierInvoiceLineKind(long InvoiceId, long LineId, InvoiceLineKind LineKind) : ICommand<InvoiceLineKind>;

/// <summary>Retrage factura din aprobare (doar cel care a trimis-o), înapoi în ciornă.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceEdit)]
[Audited("Purch.SupplierInvoice.Withdraw")]
public sealed record WithdrawSupplierInvoice(long Id) : ICommand<byte>;

/// <summary>Decizia aprobatorului nivelului curent (A5 4.5; regulile A2 3.2): 1 aprobat, 2 returnat în ciornă, 3 respins. Cine poate decide stabilește procedura.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceView)]
[Audited("Purch.SupplierInvoice.Approve")]
public sealed record DecideSupplierInvoiceApproval(long Id, byte Decision, string? Comment) : ICommand<byte>;

/// <summary>
/// Nota de credit din factura furnizorului (FS-FF) sau din retur (FS-RT), A5 4.11: asistentul alege liniile (grupul CREDIT, fără depășire); cantitățile devin negative, prețul,
/// cota și tipul TVA vin din sursă. FS-FF închide la validare diferențele „notă de credit cerută” ale facturii sursă.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceEdit)]
[Audited("Purch.SupplierCreditNote.Generate")]
public sealed record GenerateSupplierCreditNote(int TransactionTypeId, IReadOnlyList<GenerationPick> Picks, InvoiceHeaderInput Header)
    : GenerateFromSourcesCommand<SupplierInvoiceSaved>(TransactionTypeId, Picks);

/// <summary>Reducerea unei linii de factură: valoarea ei fără TVA, în moneda facturii, cu plus.</summary>
public sealed record RebatePick(long InvoiceId, long InvoiceLineId, decimal NetAmount);

/// <summary>
/// Nota de credit pentru o reducere de preț pe marfa facturată și recepționată (A5 4.11, R212), pe tranzacția notelor manuale (FS-MAN; fără ea, cea implicită): o linie
/// pe fiecare linie de factură redusă, cu valoarea dată, cota și regimul TVA din factură. La validare scade factura și corectează costul mărfii (CA).
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceEdit)]
[Audited("Purch.SupplierRebateNote.Generate")]
public sealed record GenerateSupplierRebateNote(int? TransactionTypeId, IReadOnlyList<RebatePick> Picks, InvoiceHeaderInput Header) : ICommand<SupplierInvoiceSaved>;

/// <summary>
/// Factura de avans din comandă (A5 4.9): o linie pe articolul de serviciu ales pentru avans (LineKind 4), cu suma fără TVA dată sau procentul de avans al comenzii; furnizorul
/// și moneda vin din comandă. Contare 409 = 401 și 4426 = 401.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceEdit)]
[Audited("Purch.SupplierInvoice.Advance")]
public sealed record CreateAdvanceInvoice(long OrderId, int ItemVariantId, decimal? NetAmount, int? VatRateId, InvoiceHeaderInput Header) : ICommand<SupplierInvoiceSaved>;

/// <summary>
/// Stornarea internă a unei facturi validate înregistrate greșit (A5 4.11): un document FS cu aceleași linii cu minus, în aceeași lună contabilă dacă e deschisă; legăturile
/// se dezactivează (NIR-urile redevin nefacturate). Refuzată dacă partida facturii are plăți alocate (53413).
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceReverse)]
[Audited("Purch.SupplierInvoice.Reverse")]
public sealed record ReverseSupplierInvoice(long Id, string? Reason) : ICommand<SupplierInvoiceValidated>;

internal sealed class InvoiceHeaderValidator : AbstractValidator<InvoiceHeaderInput>
{
    public InvoiceHeaderValidator()
    {
        RuleFor(x => x.SupplierDocNo).NotEmpty().WithMessage("Numărul facturii furnizorului este obligatoriu.").MaximumLength(40)
            .WithMessage("Numărul facturii are cel mult 40 de caractere.");
        RuleFor(x => x).Must(x => x.AccountingDate is null || x.AccountingDate >= x.DocumentDate).WithMessage("Data contabilă nu poate fi înaintea datei facturii.")
            .OverridePropertyName("AccountingDate");
        RuleFor(x => x).Must(x => x.DueDate is null || x.DueDate >= x.DocumentDate).WithMessage("Scadența nu poate fi înaintea datei facturii.").OverridePropertyName("DueDate");
        RuleFor(x => x.EInvoiceStatus).Must(s => s is null or 0 or 4 or 5).WithMessage("Starea e-Factura este 0, 4 sau 5.");
        RuleFor(x => x.Notes).MaximumLength(500).WithMessage("Observațiile au cel mult 500 de caractere.");
    }
}

internal sealed class GenerateSupplierInvoiceValidator : AbstractValidator<GenerateSupplierInvoice>
{
    public GenerateSupplierInvoiceValidator()
    {
        RuleFor(x => x.Picks).NotEmpty().WithMessage("Alegeți cel puțin o linie de NIR sau de comandă.");
        RuleForEach(x => x.Picks).Must(p => p.SourceDocumentType is PurchaseDocumentTypes.GoodsReceipt or PurchaseDocumentTypes.PurchaseOrder && p.SourceLineId is not null
                && p.Qty is > 0m)
            .WithMessage("Factura preia linii de NIR sau de comandă, cu cantitate pozitivă.");
        RuleFor(x => x.Header).SetValidator(new InvoiceHeaderValidator());
    }
}

internal sealed class InvoiceLineInputValidator : AbstractValidator<SupplierInvoiceLineInput>
{
    public const string RepeatedLine = "O linie a facturii apare de două ori în cerere.";

    /// <summary>Linia păstrată își duce cu ea sursa, TVA-ul și datele de comerț exterior, deci nu poate fi trimisă pe două rânduri (R315).</summary>
    public static bool EachOnce(IReadOnlyList<SupplierInvoiceLineInput> lines)
    {
        var kept = lines.Where(l => l.Id is not null).Select(l => l.Id).ToList();
        return kept.Distinct().Count() == kept.Count;
    }

    public InvoiceLineInputValidator()
    {
        RuleFor(x => x.ItemVariantId).GreaterThan(0).WithMessage("Fiecare linie a facturii are o variantă de articol.");
        RuleFor(x => x.Qty).NotEqual(0m).WithMessage("Cantitatea liniei nu poate fi zero.");
        RuleFor(x => x.UnitPrice).GreaterThanOrEqualTo(0m).WithMessage("Prețul nu poate fi negativ.");
        RuleFor(x => x.DiscountPct).InclusiveBetween(0m, 100m).When(x => x.DiscountPct is not null).WithMessage("Reducerea este între 0 și 100%.");
        RuleFor(x => x.DeductiblePct).InclusiveBetween(0m, 100m).When(x => x.DeductiblePct is not null).WithMessage("Procentul deductibil este între 0 și 100%.");
        RuleFor(x => x.NonStockAssetKind).InclusiveBetween((byte)0, (byte)2).When(x => x.NonStockAssetKind is not null)
            .WithMessage("Linia este obișnuită (0), imobilizare (1) sau investiție în curs (2).");
    }
}

internal sealed class PreviewSupplierInvoiceValidator : AbstractValidator<PreviewSupplierInvoice>
{
    public PreviewSupplierInvoiceValidator()
    {
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Factura are cel puțin o linie.");
        RuleFor(x => x.Lines).Must(InvoiceLineInputValidator.EachOnce).When(x => x.Lines is not null).WithMessage(InvoiceLineInputValidator.RepeatedLine);
        RuleForEach(x => x.Lines).SetValidator(new InvoiceLineInputValidator());
    }
}

internal sealed class SaveSupplierInvoiceValidator : AbstractValidator<SaveSupplierInvoice>
{
    public SaveSupplierInvoiceValidator()
    {
        RuleFor(x => x.Header).SetValidator(new InvoiceHeaderValidator());
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Factura are cel puțin o linie.");
        RuleFor(x => x.Lines).Must(InvoiceLineInputValidator.EachOnce).When(x => x.Lines is not null).WithMessage(InvoiceLineInputValidator.RepeatedLine);
        RuleForEach(x => x.Lines).SetValidator(new InvoiceLineInputValidator());
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal static class InvoiceErrors
{
    public static ErpException NotFound() => new(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Factura nu există.");

    public static ErpException Conflict(string code, string message) => new(ErpErrorKind.Conflict, code, message);

    /// <summary>Cantitatea și prețul sunt în limite, dar rezultatul lor nu încape în coloane.</summary>
    public static ErpException TooLarge(int line) => new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        [string.Create(CultureInfo.InvariantCulture, $"lines[{line - 1}].qty")] = ["Cantitatea sau valoarea liniei este prea mare."],
    });

    public static ErpException TotalTooLarge() => new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["lines"] = ["Valoarea totală a facturii este prea mare."],
    });

    /// <summary>Furnizorul unit cu altul, inactivat sau fără rolul de furnizor nu mai primește facturi; același refuz ca la salvare (53407).</summary>
    public static void RequireActiveSupplier(InvoicePartnerData partner)
    {
        if (!partner.IsActive || !partner.IsSupplier)
        {
            throw Conflict(InvoiceErrorCodes.SupplierInvalid, "Furnizorul este inactiv sau nu mai are rolul de furnizor.");
        }
    }
}

/// <summary>Codurile de eroare ale facturilor aruncate de handlere (A5 7).</summary>
public static class InvoiceErrorCodes
{
    public const string SupplierInvalid = "PURCH_INVOICE_SUPPLIER_INVALID";
    public const string VatRoundingExceeded = "PURCH_INVOICE_VAT_ROUNDING_EXCEEDED";
    public const string SpvRequired = "PURCH_INVOICE_SPV_REQUIRED";
    public const string OrderRequired = "PURCH_INVOICE_ORDER_REQUIRED";
    public const string CurrencyMismatch = "PURCH_INVOICE_CURRENCY_MISMATCH";
    public const string VatTypeLocked = "PURCH_INVOICE_VAT_TYPE_LOCKED";
    public const string SplitInvalid = "PURCH_INVOICE_SPLIT_INVALID";
    public const string ApprovalRequired = "PURCH_INVOICE_APPROVAL_REQUIRED";
    public const string DifferenceUndecided = "PURCH_INVOICE_DIFFERENCE_UNDECIDED";
    public const string ApproverInvalid = "PURCH_INVOICE_APPROVER_INVALID";
    public const string AdvanceExceeded = "PURCH_INVOICE_ADVANCE_EXCEEDED";
    public const string ReversalHasPayments = "PURCH_INVOICE_REVERSAL_HAS_PAYMENTS";

    /// <summary>Factura cu recepție (FF-REC) când setarea AllowInvoiceWithReceipt e oprită (R313).</summary>
    public const string WithReceiptNotAllowed = "PURCH_INVOICE_WITH_RECEIPT_NOT_ALLOWED";

    /// <summary>Factura cu recepție fără nicio linie de marfă cu cantitate pozitivă (R313).</summary>
    public const string WithReceiptNoGoods = "PURCH_INVOICE_WITH_RECEIPT_NO_GOODS";

    /// <summary>Factura cu recepție cu marfă de import: NIR-ul ei cere declarația vamală (R313).</summary>
    public const string WithReceiptImport = "PURCH_INVOICE_WITH_RECEIPT_IMPORT";

    /// <summary>Factura cu recepție cu marfă dintr-o comandă: comanda nu numără recepția făcută din factură (R289), deci marfa s-ar putea recepționa de două ori (R313).</summary>
    public const string WithReceiptFromOrder = "PURCH_INVOICE_WITH_RECEIPT_FROM_ORDER";

    /// <summary>Factura cu recepție a cărei marfă e deja pe un NIR cu documentul ei (R313).</summary>
    public const string WithReceiptReceived = "PURCH_INVOICE_WITH_RECEIPT_RECEIVED";

    /// <summary>Linia nu mai este o linie de imobilizare de preluat a unei facturi validate (53450, M2.4).</summary>
    public const string AssetLineNotPending = "PURCH_INVOICE_ASSET_LINE_NOT_PENDING";

    /// <summary>
    /// Nota de credit pe o linie de mijloc fix luată din NIR (R210) sau pe o linie al cărei fel de imobilizare s-a schimbat după salvarea notei (53420, R214).
    /// </summary>
    public const string CreditAssetLine = "PURCH_INVOICE_CREDIT_ASSET_LINE";

    /// <summary>Stornarea internă a unei facturi care are o notă de credit din ea validată (53421, R210).</summary>
    public const string HasCreditNote = "PURCH_INVOICE_HAS_CREDIT_NOTE";

    /// <summary>Validarea notei de credit din factură după ce factura corectată a fost stornată (53422, R210).</summary>
    public const string CreditInvoiceNotValidated = "PURCH_INVOICE_CREDIT_INVOICE_NOT_VALIDATED";

    /// <summary>Nota de credit din factură pe linii venite din NIR, fără motiv sau cu un motiv nevalid (53423, R210).</summary>
    public const string CreditReasonRequired = "PURCH_INVOICE_CREDIT_REASON_REQUIRED";

    /// <summary>
    /// Cantitatea notei peste limită: „facturat în plus” peste diferența facturată; FS-RT peste marfa returnată și facturată; FS-FF și FS-RT împreună peste limita
    /// comună, la marfa facturată înaintea recepției și returnată (53424, R210).
    /// </summary>
    public const string CreditQtyExceeded = "PURCH_INVOICE_CREDIT_QTY_EXCEEDED";

    /// <summary>
    /// „Se refacturează” pe o parte din linie sau pe o linie care are deja notă de credit, marfă returnată (R210) ori declarație vamală (53425, R218).
    /// </summary>
    public const string CreditWholeLine = "PURCH_INVOICE_CREDIT_WHOLE_LINE";

    /// <summary>
    /// Stornarea notei „se refacturează” când NIR-ul eliberat de ea a fost refacturat (și numai în ciornă), când marfa lui a fost returnată sau când nu mai are
    /// cantitatea de facturat (stornat, linie închisă) (53426, R210).
    /// </summary>
    public const string CreditReceiptReinvoiced = "PURCH_INVOICE_CREDIT_RECEIPT_REINVOICED";

    /// <summary>
    /// Nota „se refacturează” sau stornarea internă a facturii sosite înaintea mărfii, cât NIR-ul făcut din ea e în ciornă sau marfa primită peste factură e facturată
    /// separat (53432, R218).
    /// </summary>
    public const string ReceiptNotReleasable = "PURCH_INVOICE_RECEIPT_NOT_RELEASABLE";

    /// <summary>Nota de credit cu TVA la încasare are o linie cu TVA fără factura din care să-l scadă (53427, R160).</summary>
    public const string CreditInvoiceRequired = "PURCH_INVOICE_CREDIT_INVOICE_REQUIRED";

    /// <summary>Stornarea internă a facturii care are marfă returnată, contată ca facturată; mesajul dă ordinea stornărilor (53428, R216).</summary>
    public const string HasReturnedGoods = "PURCH_INVOICE_HAS_RETURNED_GOODS";

    /// <summary>Reducerea de preț pe o linie care nu e de marfă, nu e a unei facturi sau nu are marfa recepționată (53429, R212).</summary>
    public const string RebateInvalid = "PURCH_INVOICE_REBATE_INVALID";

    /// <summary>Reducerea de preț peste valoarea rămasă a liniei de factură (53430, R212).</summary>
    public const string RebateExceeded = "PURCH_INVOICE_REBATE_EXCEEDED";

    /// <summary>„Nu e imobilizare” pe o linie cu o notă de credit din ea, în ciornă sau validată (53431, R214).</summary>
    public const string AssetLineHasCreditNote = "PURCH_INVOICE_ASSET_LINE_HAS_CREDIT_NOTE";
}
