using Erp.Core.Contracts;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Receipts;

// NIR-ul (02.04, A4 3.2–3.3, 4.2, 4.6): modelul de citire, comenzile, interogarile si accesul la date. Handlerele sunt in GoodsReceiptHandlers.cs.

public sealed record GoodsReceiptRow(long Id, string? Number, int PartnerId, string PartnerName, int WarehouseId, DateOnly ReceiptDate, GoodsReceiptStatus Status, string CurrencyCode,
    decimal NetAmount, decimal NetAmountRon, decimal VatAmountRon, string? SupplierDocNo, decimal InvoicedPct, byte[] RowVersion);

/// <summary>Valoarea fără TVA a NIR-urilor validate într-o zi, într-o monedă (o sumă între monede diferite nu are sens).</summary>
public sealed record ReceiptCurrencyTotal(string CurrencyCode, int ReceiptCount, decimal NetAmount);

/// <summary>
/// „Recepții de azi” (A4 4.1, a4-01), numai din gestiunile utilizatorului: NIR-urile în lucru (cel mult <see cref="MaxWorking"/>, cu numărul lor total
/// și câte din toate sunt „În numărare”),
/// NIR-urile validate azi, numărate și adunate pe monede, și ultimele 10 validate sau stornate.
/// </summary>
public sealed record GoodsReceiptToday(IReadOnlyList<GoodsReceiptRow> Working, int WorkingTotal, int CountingTotal, int ValidatedCount,
    IReadOnlyList<ReceiptCurrencyTotal> ValidatedTotals, IReadOnlyList<GoodsReceiptRow> Recent)
{
    /// <summary>Câte NIR-uri în lucru aduce cel mult ecranul (TOP din usp_GoodsReceipt_Today, SP-10).</summary>
    public const int MaxWorking = 500;

    public static GoodsReceiptToday Empty { get; } = new([], 0, 0, 0, [], []);
}

public sealed record GoodsReceiptHeaderDto(long Id, string? Number, int TransactionTypeId, string TransactionCode, TransactionMode TransactionMode, string Behavior, int PartnerId,
    string PartnerName, int? DepotId, int WarehouseId, DateOnly ReceiptDate, DateOnly AccountingDate, string CurrencyCode, decimal ExchangeRate, DateOnly? ExchangeRateDate,
    SupplierDocKind SupplierDocKind, string? SupplierDocNo, DateOnly? SupplierDocDate, GoodsReceiptStatus Status, bool IsReversal, long? ReversalOfId, long? ReversedById,
    decimal NetAmount, decimal NetAmountRon, decimal VatAmountRon, DateTime? ValidatedAt, int? ValidatedBy, string? Notes, int CreatedBy, byte[] RowVersion,
    bool IsBlind = false, DateTime? CountingClosedAt = null, bool RecountUsed = false);

/// <summary>Linia NIR-ului: cele patru cantitati (pe document, numarata, acceptata, refuzata), pretul, valorile si cat s-a facturat din cantitatea acceptata (A4 3.3).</summary>
public sealed record GoodsReceiptLineDto(long Id, short LineNumber, int ItemVariantId, string VariantCode, string VariantName, int UomId, string UomCode, decimal UomFactor,
    decimal? DocQty, decimal? ExpectedQty, decimal CountedQty, decimal AcceptedQty, decimal RefusedQty, decimal AcceptedQtyBase, decimal UnitPrice, decimal DiscountPct, int VatRateId,
    decimal VatPercent, decimal NetAmount, decimal NetAmountRon, decimal VatAmountRon, decimal UnitCostRon, int? CostCenterId, int? ProjectId, bool CloseSourceRemainder,
    string? OverToleranceReason, string? Notes, decimal InvoicedBase, decimal? PreviousCountedQty = null, bool IsReversed = false, bool IsStockable = true,
    byte NonStockAssetKind = 0);

public sealed record ReceiptTrackingDto(long Id, long LineId, short Seq, decimal Qty, decimal QtyBase, string? LotCode, DateOnly? ProductionDate, DateOnly? ExpiryDate,
    string? SerialNo, string? Gs1Raw, int? LotId, int? SerialId, long? StockMovementId);

/// <summary>O linie sursa a unei linii de NIR (comanda sau avizul), cu numarul documentului ei.</summary>
public sealed record ReceiptSourceDto(long LineId, string SourceDocumentType, long SourceDocumentId, long SourceLineId, string? SourceNumber);

public sealed record GoodsReceiptDetail(GoodsReceiptHeaderDto Header, IReadOnlyList<GoodsReceiptLineDto> Lines, IReadOnlyList<ReceiptTrackingDto> Tracking,
    IReadOnlyList<ReceiptSourceDto> Sources, IReadOnlyList<ReceiptDiscrepancyDto>? Discrepancies = null);

public sealed record GoodsReceiptSaved(long Id, byte[] RowVersion, IReadOnlyList<string> Warnings);

/// <summary>Rezultatul validarii: numarul, valorile in lei si mutarile de stoc scrise (goale fara Stocuri licentiat).</summary>
public sealed record GoodsReceiptValidated(long Id, string Number, GoodsReceiptStatus Status, decimal NetAmountRon, decimal VatAmountRon, IReadOnlyList<long> StockMovementIds,
    byte[] RowVersion);

// ---------- Surse si salvare ----------

/// <summary>
/// O linie sursa aleasa in asistentul de generare, mapata pe linia NIR-ului (usp_GoodsReceipt_SourceLines). Pe aviz, OrderLineId e linia de comanda din spatele liniei
/// (legatura DELIVER); fara comanda, pretul e cel de pe aviz sau lipseste (UnitPrice gol).
/// </summary>
public sealed record ReceiptSourceLine(string SourceDocumentType, long SourceDocumentId, long SourceLineId, decimal PickQtyBase, int ItemVariantId, int UomId, decimal UomFactor,
    decimal? UnitPrice, decimal DiscountPct, int VatRateId, int? CostCenterId, int? ProjectId, int PartnerId, string CurrencyCode, int? WarehouseId, int? DepotId, long? OrderId,
    long? OrderLineId, DateOnly SourceDate, long? NoteId, string? SupplierDocNo, DateOnly? SupplierDocDate, string? DeclaredLotCode, DateOnly? DeclaredExpiryDate, bool IsStockable,
    int BaseUomId);

/// <summary>Sursa unei linii de NIR, scrisa la generare (usp_GoodsReceipt_SetSources) si citita la refacerea legaturilor.</summary>
public sealed record ReceiptLineSource(long LineId, string SourceDocumentType, long SourceDocumentId, long SourceLineId);

/// <summary>Sursa unei linii de NIR, cu legaturile ei in ciorna (<c>DraftQty</c>) si active (<c>ActiveQty</c>), in UM de baza.</summary>
public sealed record ReceiptSourceRow(long DestLineId, string SourceDocumentType, long SourceDocumentId, long SourceLineId, decimal DraftQty, decimal ActiveQty = 0m);

public sealed record ReceiptTrackingInput(short? Seq, decimal Qty, string? LotCode, DateOnly? ProductionDate, DateOnly? ExpiryDate, string? SerialNo, string? Gs1Raw);

/// <summary>
/// O linie de salvat. Id gol = linie noua (doar la NIR manual). UomId gol = UM de baza a articolului; RefusedQty gol = 0; UnitPrice gol = pretul din lista furnizorului
/// (NIR-MAN) sau cel al sursei (alt pret cere Purch.Receipt.EditPrice); VatRateId gol = cota din articol. Tracking gol = un singur rand fara lot, pe cantitatea acceptata.
/// OverToleranceReason: motivul acceptarii peste toleranta, cerut celui cu dreptul AcceptOverTolerance. NonStockAssetKind (02.15 M2.4b): 1 = articolul nestocabil e un mijloc fix
/// receptionat inaintea facturii (231.PRL = 408, coada „Imobilizari de preluat”); gol = propus din articol si prag pe NIR-ul in lei, 0 = linie obisnuita.
/// </summary>
public sealed record GoodsReceiptLineInput(long? Id, int ItemVariantId, int? UomId, decimal CountedQty, decimal? RefusedQty, decimal? UnitPrice, decimal? DiscountPct, int? VatRateId,
    int? CostCenterId, int? ProjectId, bool CloseSourceRemainder, string? OverToleranceReason, string? Notes, IReadOnlyList<ReceiptTrackingInput>? Tracking,
    byte? NonStockAssetKind = null);

public sealed record ReceiptTrackingSave(short Seq, decimal Qty, string? LotCode, DateOnly? ProductionDate, DateOnly? ExpiryDate, string? SerialNo, string? Gs1Raw);

public sealed record ReceiptLineSave(long? Id, int LineNumber, int ItemVariantId, int UomId, decimal UomFactor, decimal? DocQty, decimal? ExpectedQty, decimal CountedQty,
    decimal AcceptedQty, decimal RefusedQty, decimal UnitPrice, decimal DiscountPct, int VatRateId, decimal NetAmount, decimal NetAmountRon, decimal VatAmountRon, decimal UnitCostRon,
    int? CostCenterId, int? ProjectId, bool CloseSourceRemainder, string? OverToleranceReason, string? Notes, IReadOnlyList<ReceiptTrackingSave> Tracking,
    byte NonStockAssetKind = 0);

public sealed record ReceiptSave(long? Id, int? TransactionTypeId, int PartnerId, int? DepotId, int WarehouseId, DateOnly ReceiptDate, string CurrencyCode, decimal ExchangeRate,
    DateOnly? ExchangeRateDate, byte SupplierDocKind, string? SupplierDocNo, DateOnly? SupplierDocDate, string? Notes, decimal NetAmount, decimal NetAmountRon, decimal VatAmountRon,
    IReadOnlyList<ReceiptLineSave> Lines, byte[]? RowVersion, bool IsBlind = false);

/// <summary>Rezultatul salvarii in SQL: Id-ul, versiunea si Id-urile liniilor dupa numarul lor.</summary>
public sealed record ReceiptWritten(long Id, byte[] RowVersion, IReadOnlyDictionary<int, long> LineIds);

/// <summary>Un rand de urmarire al NIR-ului de stornare si cel al originalului din care vine (cu miscarea lui de stoc, de stornat).</summary>
public sealed record ReceiptTrackingMap(long OldTrackingId, long NewTrackingId, long? OldMovementId);

/// <summary>NIR-ul de stornare scris in SQL: Id-ul, versiunea, daca originalul e complet stornat, perechile de linii (veche → noua) si de randuri de urmarire.</summary>
public sealed record ReceiptReversalWritten(long Id, byte[] RowVersion, bool FullyReversed, IReadOnlyDictionary<long, long> LineMap, IReadOnlyList<ReceiptTrackingMap> TrackingMap);

/// <summary>Randul de urmarire completat la validare cu rezultatul mutarii de stoc.</summary>
public sealed record ReceiptMovementRow(long TrackingId, long? StockMovementId, int? LotId, int? SerialId, decimal? CostAmountRon = null);

public interface IGoodsReceiptStore
{
    Task<IReadOnlyList<GoodsReceiptRow>> ListAsync(int companyId, GoodsReceiptStatus? status, int? partnerId, int? warehouseId, DateOnly? from, DateOnly? to, CancellationToken ct);

    /// <summary>Gestiunile în care firma are NIR-uri, pentru restrângerea pe gestiunile utilizatorului (usp_GoodsReceipt_Warehouses).</summary>
    Task<IReadOnlyList<int>> GetWarehousesAsync(int companyId, CancellationToken ct);

    /// <summary>„Recepții de azi” din gestiunile date, cu „azi” = ziua României (usp_GoodsReceipt_Today).</summary>
    Task<GoodsReceiptToday> GetTodayAsync(int companyId, IReadOnlyCollection<int> warehouseIds, DateOnly today, CancellationToken ct);

    Task<GoodsReceiptDetail?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<IReadOnlyList<ReceiptSourceLine>> GetSourceLinesAsync(int companyId, IReadOnlyList<GenerationPick> picks, CancellationToken ct);

    Task<ReceiptWritten> SaveAsync(int companyId, ReceiptSave receipt, int userId, CancellationToken ct);

    Task SetSourcesAsync(int companyId, long receiptId, IReadOnlyList<ReceiptLineSource> sources, CancellationToken ct);

    Task<IReadOnlyList<ReceiptSourceRow>> GetSourcesAsync(int companyId, long receiptId, CancellationToken ct);

    Task<byte[]> ValidateAsync(int companyId, long id, string number, DateOnly today, int userId, CancellationToken ct);

    Task SetMovementsAsync(int companyId, IReadOnlyList<ReceiptMovementRow> rows, CancellationToken ct);

    Task CancelAsync(int companyId, long id, int userId, CancellationToken ct);

    Task<IReadOnlyList<ReceivedNotInvoicedRow>> GetReceivedNotInvoicedAsync(int companyId, DateOnly asOf, CancellationToken ct);

    /// <summary>NIR-ul în lucru sau validat care are ca document factura dată a furnizorului; null = marfa ei nu e pe niciun NIR.</summary>
    Task<ReceiptOfInvoice?> FindOfInvoiceAsync(int companyId, int partnerId, string supplierDocNo, DateOnly documentDate, CancellationToken ct);

    /// <summary>NIR-ul validat al furnizorului cu una din variante încă nefacturată, primit cu cel mult 60 de zile înaintea facturii (ca sursele propuse în inbox); null = niciunul.</summary>
    Task<UninvoicedReceipt?> FindUninvoicedAsync(int companyId, int partnerId, DateOnly documentDate, IReadOnlyCollection<int> variantIds, CancellationToken ct);

    /// <summary>Setarile recepției și termenul minim al furnizorului (usp_GoodsReceipt_RuleData).</summary>
    Task<ReceiptRuleData> GetRuleDataAsync(int companyId, int partnerId, CancellationToken ct);

    /// <summary>„Termină numărarea”: din „În numărare” în ciornă (usp_GoodsReceipt_SetCounting). Întoarce versiunea nouă.</summary>
    Task<byte[]> FinishCountingAsync(int companyId, long id, int userId, CancellationToken ct);

    /// <summary>Renumărarea unică a liniilor alese: le golește și readuce NIR-ul „În numărare” (usp_GoodsReceipt_Recount). Întoarce versiunea nouă.</summary>
    Task<byte[]> RecountAsync(int companyId, long id, IReadOnlyList<long> lineIds, int userId, CancellationToken ct);

    /// <summary>Înlocuiește diferențele NIR-ului în ciornă (usp_GoodsReceipt_SaveDiscrepancies).</summary>
    Task SaveDiscrepanciesAsync(int companyId, long id, IReadOnlyList<ReceiptDiscrepancyDto> rows, int userId, CancellationToken ct);

    /// <summary>Creeaza NIR-ul de stornare (usp_GoodsReceipt_Reverse): liniile alese (gol = toate cele nestornate), cu numarul dat; verificarile 53310, 53311 si 53325 sunt in SQL.</summary>
    Task<ReceiptReversalWritten> ReverseAsync(int companyId, long id, IReadOnlyList<long>? lineIds, string number, DateOnly reversalDate, DateOnly today, string? reason, int userId, CancellationToken ct);
}

/// <summary>NIR-ul care are deja documentul unei facturi a furnizorului; fără număr = în ciornă sau în numărare.</summary>
public sealed record ReceiptOfInvoice(long Id, string? Number);

/// <summary>NIR-ul validat care are marfa unei linii scrise de mână, încă nefacturată.</summary>
public sealed record UninvoicedReceipt(long Id, string Number, int ItemVariantId);

/// <summary>Setările recepției citite împreună cu termenul minim rămas al furnizorului (A4 3.6): cel al furnizorului suprascrie procentul firmei.</summary>
public sealed record ReceiptRuleData(bool BlindReceipt, bool BlindRecountAllowed, byte ReceiptCommitteeMode, decimal? ReceiptCommitteeAboveRon, decimal ReceiptMinShelfLifePct);

/// <summary>O diferență a unei linii de NIR (A4 3.4); IsAuto = calculată din numărare, termene sau cantitatea refuzată, nu introdusă de gestionar.</summary>
public sealed record ReceiptDiscrepancyDto(long Id, long LineId, DiscrepancyKind Kind, decimal Qty, DiscrepancyDecision Decision, int? ReasonId, string? Notes, bool IsAuto);

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptView)]
public sealed record ListGoodsReceipts(GoodsReceiptStatus? Status = null, int? PartnerId = null, int? WarehouseId = null, DateOnly? From = null, DateOnly? To = null)
    : IQuery<IReadOnlyList<GoodsReceiptRow>>;

/// <summary>Ecranul „Recepții de azi” (A4 4.1): ce e în lucru, ce s-a validat azi și ultimele NIR-uri, din gestiunile utilizatorului.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptView)]
public sealed record GetGoodsReceiptsToday : IQuery<GoodsReceiptToday>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptView)]
public sealed record GetGoodsReceipt(long Id) : IQuery<GoodsReceiptDetail>;

/// <summary>Recepționat și nefacturat la o dată (A4 10, „Recepții nefacturate (408)”): NIR-urile cu valoarea nefacturată, pe furnizor.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptView)]
public sealed record GetReceivedNotInvoiced(DateOnly AsOf) : IQuery<IReadOnlyList<ReceivedNotInvoicedRow>>;

/// <summary>
/// Salveaza (Id gol = nou) un NIR manual (NIR-MAN) in ciorna sau modifica ciorna oricarui NIR: cantitatile numarate si refuzate, loturile, termenele si seriile, preturile. La un NIR
/// generat din surse liniile raman cele preluate; schimbarea cantitatii acceptate reface legaturile in ciorna si, peste disponibil plus toleranta, cere
/// Purch.Receipt.AcceptOverTolerance si motiv pe linie (53303). Fara document al furnizorului NIR-ul cere Purch.Receipt.NoSupplierDoc.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptEdit)]
[Audited("Purch.GoodsReceipt.Save")]
public sealed record SaveGoodsReceipt(long? Id, int? TransactionTypeId, int PartnerId, int? DepotId, int WarehouseId, DateOnly ReceiptDate, string? CurrencyCode, SupplierDocKind? DocKind,
    string? SupplierDocNo, DateOnly? SupplierDocDate, string? Notes, IReadOnlyList<GoodsReceiptLineInput> Lines, byte[]? RowVersion) : ICommand<GoodsReceiptSaved>;

/// <summary>
/// NIR-ul din comanda (NIR-CF) sau din aviz (NIR-AV): asistentul de generare alege liniile sursa si cantitatile (UM de baza); se creeaza cate un NIR pe gestiune, cu cantitatile
/// numarate = acceptate = cele de pe document si legaturile RECEIVE in ciorna. Furnizorul si moneda trebuie sa fie aceleasi pe toate sursele (53321).
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptEdit)]
[Audited("Purch.GoodsReceipt.Generate")]
public sealed record GenerateGoodsReceipt(int TransactionTypeId, IReadOnlyList<GenerationPick> Picks, DateOnly? ReceiptDate, int? WarehouseId)
    : GenerateFromSourcesCommand<IReadOnlyList<GoodsReceiptSaved>>(TransactionTypeId, Picks);

/// <summary>
/// Valideaza NIR-ul intr-o singura tranzactie (A4 4.6): verificarile, numarul din seria NIR, stocul (IStockLedger, tipul RECEIPT_PURCHASE), legaturile active, inchiderea restului
/// liniilor marcate sau sub UnderDeliveryAutoClosePct, starea comenzilor si avizelor, evenimentul cu blocul de contare. O eroare la oricare pas anuleaza tot.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptValidate)]
[Audited("Purch.GoodsReceipt.Validate")]
/// <param name="ConfirmNegativeMarkup">În gestiunea la preț cu amănuntul, adaosul negativ pe o linie cere confirmarea explicită (A4 4.8, decizia 11).</param>
public sealed record ValidateGoodsReceipt(long Id, bool ConfirmNegativeMarkup = false) : ICommand<GoodsReceiptValidated>;

/// <summary>
/// „Termină numărarea” la recepția oarbă (A4 4.3 pasul 3): fixează cantitățile numărate, trece NIR-ul din „În numărare” în ciornă și calculează diferențele; abia apoi
/// se văd cantitatea de pe document și cea așteptată.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptEdit)]
[Audited("Purch.GoodsReceipt.FinishCount")]
public sealed record FinishReceiptCount(long Id) : ICommand<GoodsReceiptSaved>;

/// <summary>
/// Renumărarea unică a liniilor cu diferențe (A4 4.3 pasul 4, cu BlindRecountAllowed): liniile alese își ascund din nou cantitatea așteptată, a doua numărare le înlocuiește
/// pe prima (care rămâne în PreviousCountedQty), iar NIR-ul revine „În numărare”.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptEdit)]
[Audited("Purch.GoodsReceipt.Recount")]
public sealed record RequestReceiptRecount(long Id, IReadOnlyList<long> LineIds) : ICommand<GoodsReceiptSaved>;

/// <summary>Rezultatul stornarii: NIR-ul de stornare (numarul lui), daca originalul e complet stornat si miscarile de stoc de stornare (goale fara Stocuri licentiat).</summary>
public sealed record GoodsReceiptReversed(long ReversalId, string Number, bool FullyReversed, IReadOnlyList<long> StockMovementIds, byte[] RowVersion);

/// <summary>
/// Stornarea unui NIR validat, nefacturat si fara retur, integral sau pe liniile alese (A4 4.10, decizia 13): NIR de stornare cu numar nou din seria NIR, stornarea miscarilor
/// de stoc la costul lor, dezactivarea legaturilor (restul comenzii sau avizului creste la loc, iar comanda inchisa automat se redeschide) si evenimentul ReceptieNIRStornata
/// cu blocul contabil de semn opus. Factura legata: 53310; retur legat: 53311; costul corectat de o reducere de pret: 53325. Data implicita e azi.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptReverse)]
[Audited("Purch.GoodsReceipt.Reverse")]
public sealed record ReverseGoodsReceipt(long Id, IReadOnlyList<long>? LineIds, DateOnly? ReversalDate, string? Reason) : ICommand<GoodsReceiptReversed>;

internal sealed class ReverseGoodsReceiptValidator : AbstractValidator<ReverseGoodsReceipt>
{
    public ReverseGoodsReceiptValidator()
    {
        RuleFor(x => x.LineIds).Must(ids => ids is null || ids.Count > 0).WithMessage("Alegeți cel puțin o linie de stornat sau stornați tot NIR-ul.");
        RuleFor(x => x.Reason).MaximumLength(500).WithMessage("Motivul are cel mult 500 de caractere.");
    }
}

/// <summary>Anuleaza o ciorna de NIR; legaturile in ciorna se elibereaza, iar avizul sursa revine in „Sosit”.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptEdit)]
[Audited("Purch.GoodsReceipt.Cancel")]
public sealed record CancelGoodsReceipt(long Id) : ICommand<bool>;

/// <summary>Un rând de urmărire (lot, serie, termen), dat pe NIR sau la validarea facturii cu recepție.</summary>
internal sealed class ReceiptTrackingValidator : AbstractValidator<ReceiptTrackingInput>
{
    public ReceiptTrackingValidator()
    {
        RuleFor(x => x.Qty).GreaterThan(0m).WithMessage("Cantitatea unui lot sau a unei serii trebuie să fie pozitivă.");
        RuleFor(x => x.LotCode).MaximumLength(60).WithMessage("Codul lotului are cel mult 60 de caractere.");
        RuleFor(x => x.SerialNo).MaximumLength(100).WithMessage("Seria are cel mult 100 de caractere.");
    }
}

internal sealed class SaveGoodsReceiptValidator : AbstractValidator<SaveGoodsReceipt>
{
    public SaveGoodsReceiptValidator()
    {
        RuleFor(x => x.PartnerId).GreaterThan(0).WithMessage("Alegeți furnizorul.");
        RuleFor(x => x.WarehouseId).GreaterThan(0).WithMessage("Alegeți gestiunea.");
        RuleFor(x => x.CurrencyCode).Length(3).When(x => x.CurrencyCode is not null).WithMessage("Moneda are trei litere.");
        RuleFor(x => x.SupplierDocNo).MaximumLength(40).WithMessage("Numărul documentului furnizorului are cel mult 40 de caractere.");
        RuleFor(x => x.Notes).MaximumLength(500).WithMessage("Nota are cel mult 500 de caractere.");
        RuleFor(x => x.Lines).NotEmpty().WithMessage("NIR-ul trebuie să aibă cel puțin o linie.");
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.ItemVariantId).GreaterThan(0).WithMessage("Alegeți varianta articolului.");
            line.RuleFor(l => l.CountedQty).GreaterThanOrEqualTo(0m).WithMessage("Cantitatea numărată nu poate fi negativă.");
            line.RuleFor(l => l.RefusedQty).GreaterThanOrEqualTo(0m).When(l => l.RefusedQty is not null).WithMessage("Cantitatea refuzată nu poate fi negativă.");
            line.RuleFor(l => l).Must(l => (l.RefusedQty ?? 0m) <= l.CountedQty).WithMessage("Cantitatea refuzată nu poate depăși cantitatea numărată.");
            line.RuleFor(l => l.UnitPrice).GreaterThanOrEqualTo(0m).When(l => l.UnitPrice is not null).WithMessage("Prețul nu poate fi negativ.");
            line.RuleFor(l => l.DiscountPct).InclusiveBetween(0m, 100m).When(l => l.DiscountPct is not null).WithMessage("Reducerea este între 0 și 100%.");
            line.RuleFor(l => l.OverToleranceReason).MaximumLength(500).WithMessage("Motivul are cel mult 500 de caractere.");
            line.RuleFor(l => l.Notes).MaximumLength(500).WithMessage("Nota liniei are cel mult 500 de caractere.");
            line.RuleForEach(l => l.Tracking).SetValidator(new ReceiptTrackingValidator());
        });
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class RequestReceiptRecountValidator : AbstractValidator<RequestReceiptRecount>
{
    public RequestReceiptRecountValidator()
    {
        RuleFor(x => x.LineIds).NotEmpty().WithMessage("Alegeți liniile de renumărat.");
    }
}

internal sealed class GenerateGoodsReceiptValidator : AbstractValidator<GenerateGoodsReceipt>
{
    public GenerateGoodsReceiptValidator()
    {
        RuleFor(x => x.Picks).NotEmpty().WithMessage("Alegeți cel puțin o linie sursă.");
    }
}

/// <summary>Cantitatea acceptată și valoarea liniilor corectate în formular, înainte de salvare (UI-05), în ordinea lor.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptEdit)]
public sealed record PreviewReceiptAmounts(IReadOnlyList<ReceiptAmountLine> Lines) : IQuery<IReadOnlyList<ReceiptLineAmounts>>;

public sealed record ReceiptAmountLine(decimal CountedQty, decimal RefusedQty, decimal UnitPrice, decimal DiscountPct);

public sealed record ReceiptLineAmounts(decimal AcceptedQty, decimal NetAmount);

public sealed class PreviewReceiptAmountsValidator : AbstractValidator<PreviewReceiptAmounts>
{
    public PreviewReceiptAmountsValidator()
    {
        RuleFor(x => x.Lines).NotNull();
        RuleForEach(x => x.Lines).Must(l => PreviewLimits.Accepts(l.CountedQty) && PreviewLimits.Accepts(l.RefusedQty) && PreviewLimits.Accepts(l.UnitPrice)
                && l.DiscountPct is >= 0m and <= 100m)
            .WithMessage("Cantitatea, prețul sau reducerea liniei nu sunt valide.");
    }
}

internal sealed class PreviewReceiptAmountsHandler(GoodsReceiptBuilder builder) : IQueryHandler<PreviewReceiptAmounts, IReadOnlyList<ReceiptLineAmounts>>
{
    public Task<IReadOnlyList<ReceiptLineAmounts>> Handle(PreviewReceiptAmounts request, CancellationToken cancellationToken) =>
        builder.PreviewAsync(request.Lines, cancellationToken);
}
