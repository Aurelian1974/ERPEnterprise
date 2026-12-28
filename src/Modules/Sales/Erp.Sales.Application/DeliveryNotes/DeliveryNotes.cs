using Erp.Core.Contracts;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.DeliveryNotes;

// Vanzari V4.1 (02.03, V4 3.2, 3.3, 3.8): avizul din comanda (AV-CV) sau fara comanda (AV-MAN), validarea cu iesirea din stoc si consumul rezervarii,
// stornarea avizului nefacturat (AV-STO, document separat validat direct).

public sealed record SalesDeliveryNoteRow(long Id, string? Number, DateOnly DocDate, string TransactionCode, bool IsReversal, long? ReversalOfId, int PartnerId,
    string PartnerName, int WarehouseId, string CurrencyCode, decimal NetAmount, decimal TotalAmount, decimal TotalAmountRon, SalesDeliveryNoteStatus Status,
    byte ETransportStatus, string? Uit, long? DeliveryOrderId, long? DeliveryPlanId, bool IsConsignment, DateTime? DeliveredAt);

public sealed record SalesDeliveryNoteHeaderDto(long Id, string? Number, DateOnly DocDate, int TransactionTypeId, string TransactionCode, string Behavior,
    bool IsInvoiceDelivery, bool IsReversal, long? ReversalOfId, string? ReversalOfNumber, int? ReasonId, string? ReasonNote, int PartnerId, string PartnerName,
    int? DeliveryPointId, int? PayerPartnerId, int WarehouseId, int? DepotId, string? CustomerOrderRef, string CurrencyCode, decimal ExchangeRate,
    int? ShippingMethodId, int? CarrierPartnerId, string? VehicleNo, string? TrailerNo, string? DriverName, string? DelegateName, string? DelegateIdDocument,
    DateTime? DispatchAt, short? PackagesCount, decimal NetWeightKg, decimal GrossWeightKg, byte ETransportStatus, string? Uit, DateOnly? UitValidUntil,
    decimal NetAmount, decimal VatAmount, decimal TotalAmount, decimal NetAmountRon, decimal VatAmountRon, decimal TotalAmountRon, decimal CostAmountRon,
    bool PrintValues, SalesDeliveryNoteStatus Status, string? NoteToCustomer, DateTime CreatedAt, int CreatedBy, string CreatedByName, DateTime? ValidatedAt,
    byte[] RowVersion, long? DeliveryOrderId, string? DeliveryOrderNumber, int? ConsignmentWarehouseId, long? DeliveryPlanId, string? DeliveryPlanNumber,
    DateTime? DeliveredAt, string? ReceivedByName, int? PodAttachmentId, DateTime? ConfirmedAt, string? DestinationCountryCode)
{
    public bool IsConsignment => ConsignmentWarehouseId is not null;
}

/// <summary>
/// Linia avizului: sursa (linia comenzii sau linia stornata, linia dispozitiei), valorile, costul de la Stocuri, cat s-a stornat (validat), facturat sau e in
/// stornarea in ciorna a refuzului, cantitatea primita la confirmare, masa si codul NC (e-Transport).
/// </summary>
public sealed record SalesDeliveryNoteLineDto(long Id, short LineNo, long? SalesOrderLineId, long? SalesOrderId, string? SalesOrderNumber, long? ReversalOfLineId,
    int ItemVariantId, string VariantCode, string VariantName, bool IsStockable, int UomId, string UomCode, decimal Qty, decimal QtyBase, decimal? ListPrice,
    decimal UnitPrice, decimal DiscountPct, int VatRateId, decimal VatPercent, decimal NetAmount, decimal VatAmount, decimal NetAmountRon, decimal VatAmountRon,
    decimal? UnitCostRon, decimal? CostAmountRon, string? CustomerItemCode, short? MinShelfLifeDays, decimal ReversedQtyBase, decimal InvoicedQtyBase,
    long? DeliveryOrderLineId, decimal? ReceivedQtyBase, int? ReceiveDifferenceReasonId, decimal PendingReversalQtyBase, decimal UnitGrossWeightKg,
    decimal UnitNetWeightKg, string? CnCode)
{
    /// <summary>Ce a iesit din linie: stornarile (validate si in ciorna), returul nefacturat si partea facturata. Numai pentru calculele serverului.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public decimal SettledQtyBase => ReversedQtyBase + PendingReversalQtyBase + InvoicedQtyBase;

    /// <summary>Ce se mai poate storna.</summary>
    public decimal ReversibleQtyBase => QtyBase - SettledQtyBase;
}

/// <summary>Un lot al liniei (LotId gol = articol fara lot), cu miscarea de stoc, costul si cat s-a stornat din el.</summary>
public sealed record SalesDeliveryNoteLotDto(long Id, long LineId, int? LotId, int? SerialId, string? LotCode, DateOnly? ExpiryDate, decimal QtyBase,
    long? ReversalOfLotId, long? StockMovementId, decimal? UnitCostRon, decimal? CostAmountRon, decimal ReversedQtyBase, long? DeliveryOrderPickId);

public sealed record SalesDeliveryNoteDetail(SalesDeliveryNoteHeaderDto Header, IReadOnlyList<SalesDeliveryNoteLineDto> Lines, IReadOnlyList<SalesDeliveryNoteLotDto> Lots);

/// <summary>Starea avizului dupa validare sau stornare, cu avertizarile care nu blocheaza (creditul in avertizare).</summary>
public sealed record DeliveryNoteState(long Id, string? Number, SalesDeliveryNoteStatus Status, byte[] RowVersion, IReadOnlyList<string> Warnings);

// ---------- Ce citeste si scrie aplicatia ----------

/// <summary>O linie de comanda ceruta de aviz, cu antetul comenzii, valorile ei si restul deschis.</summary>
public sealed record DeliverySourceLine(long SalesOrderId, string? SalesOrderNumber, SalesOrderStatus OrderStatus, int PartnerId, int? DeliveryPointId,
    int? PayerPartnerId, int WarehouseId, string CurrencyCode, decimal ExchangeRate, string? CustomerOrderRef, int? ShippingMethodId, bool CreditHold,
    bool AdvanceHold, bool ApprovalHold, long LineId, int ItemVariantId, bool IsStockable, int UomId, decimal Qty, decimal QtyBase, decimal? ListPrice,
    decimal? UnitPrice, decimal ManualDiscountPct, int? VatRateId, decimal VatPercent, decimal NetAmount, decimal VatAmount, string? CustomerItemCode,
    short? MinShelfLifeDays, decimal OpenQtyBase, decimal DraftQtyBase, decimal PreparingQtyBase, bool AllowPartialDelivery, byte ReservationPriority,
    decimal UnitGrossWeightKg)
{
    /// <summary>Ce se mai poate pune pe un aviz direct sau pe o dispozitie: restul deschis fara avizele in ciorna si fara ce e in pregatire.</summary>
    public decimal FreeQtyBase => Math.Max(0m, OpenQtyBase - DraftQtyBase - PreparingQtyBase);
}

public sealed record DeliveryLotSave(int? LotId, int? SerialId, string? LotCode, DateOnly? ExpiryDate, decimal QtyBase, long? DeliveryOrderPickId = null);

public sealed record DeliveryLineSave(short LineNo, long? SalesOrderLineId, int ItemVariantId, int UomId, decimal Qty, decimal QtyBase, decimal? ListPrice,
    decimal UnitPrice, decimal DiscountPct, int VatRateId, decimal VatPercent, decimal NetAmount, decimal VatAmount, decimal NetAmountRon, decimal VatAmountRon,
    string? CustomerItemCode, short? MinShelfLifeDays, IReadOnlyList<DeliveryLotSave> Lots, long? DeliveryOrderLineId = null);

public sealed record DeliveryNoteSave(long? Id, int TransactionTypeId, DateOnly DocDate, int PartnerId, int? DeliveryPointId, int? PayerPartnerId,
    int WarehouseId, int? DepotId, string? CustomerOrderRef, string CurrencyCode, decimal ExchangeRate, int? ShippingMethodId, int? CarrierPartnerId,
    string? VehicleNo, string? TrailerNo, string? DriverName, string? DelegateName, string? DelegateIdDocument, short? PackagesCount, decimal NetWeightKg,
    decimal GrossWeightKg, decimal NetAmount, decimal VatAmount, decimal TotalAmount, decimal NetAmountRon, decimal VatAmountRon, decimal TotalAmountRon,
    bool PrintValues, string? NoteToCustomer, IReadOnlyList<DeliveryLineSave> Lines, byte[]? RowVersion, long? DeliveryOrderId = null,
    int? ConsignmentWarehouseId = null, bool IsInvoiceDelivery = false);

public sealed record DeliveryNoteWritten(long Id, byte[] RowVersion, IReadOnlyDictionary<short, long> LineIds);

public sealed record DeliveryLotWrite(long LineId, int? LotId, int? SerialId, string? LotCode, DateOnly? ExpiryDate, decimal QtyBase,
    long? DeliveryOrderPickId = null);

public sealed record DeliveryLotRow(long Id, long LineId, int? LotId, int? SerialId, decimal QtyBase, long? DeliveryOrderPickId);

public sealed record DeliveryMovement(long LotRowId, long MovementId, decimal CostAmountRon);

public sealed record DeliveryReversalLotSave(long ReversalOfLotId, decimal QtyBase);

public sealed record DeliveryReversalLineSave(short LineNo, long ReversalOfLineId, decimal Qty, decimal QtyBase, decimal NetAmount, decimal VatAmount,
    decimal NetAmountRon, decimal VatAmountRon, IReadOnlyList<DeliveryReversalLotSave> Lots);

public sealed record DeliveryReversalSave(long ReversalOfId, int TransactionTypeId, string? Number, DateOnly DocDate, int ReasonId, string? ReasonNote,
    decimal NetAmount, decimal VatAmount, decimal NetAmountRon, decimal VatAmountRon, IReadOnlyList<DeliveryReversalLineSave> Lines, bool Draft = false);

public sealed record ReversalLotRow(long Id, long LineId, long ReversalOfLotId);

public sealed record DeliveryReversalWritten(long Id, byte[] RowVersion, IReadOnlyDictionary<short, long> LineIds, IReadOnlyList<ReversalLotRow> Lots);

/// <summary>Accesul la date al avizelor (sales.usp_DeliveryNote_*).</summary>
public interface IDeliveryNoteStore
{
    Task<IReadOnlyList<DeliverySourceLine>> GetOrderLinesAsync(int companyId, IReadOnlyCollection<long> lineIds, CancellationToken ct);

    Task<DeliveryNoteWritten> SaveAsync(int companyId, DeliveryNoteSave save, int userId, CancellationToken ct);

    Task<SalesDeliveryNoteDetail?> GetAsync(int companyId, long id, int userId, DateOnly today, CancellationToken ct);

    Task<IReadOnlyList<SalesDeliveryNoteRow>> ListAsync(int companyId, GetDeliveryNotes query, int userId, DateOnly today, CancellationToken ct);

    Task DeleteAsync(int companyId, long id, byte[] rowVersion, CancellationToken ct);

    Task<IReadOnlyList<DeliveryLotRow>> ValidateAsync(int companyId, long id, string number, IReadOnlyList<DeliveryLotWrite> lots, byte[] rowVersion, int userId,
        CancellationToken ct);

    Task<byte[]> SetMovementsAsync(int companyId, long id, IReadOnlyList<DeliveryMovement> movements, CancellationToken ct);

    /// <summary>
    /// Blocheaza avizele pana la sfarsitul tranzactiei (sales.usp_DeliveryNote_Lock): valoarea unei parti se calculeaza din ce a iesit deja din linie, deci
    /// avizul se citeste dupa blocare, iar blocarea se ia dupa numarul documentului (aceeasi ordine in toate operatiile).
    /// </summary>
    Task LockAsync(int companyId, IReadOnlyCollection<long> ids, CancellationToken ct);

    Task<DeliveryReversalWritten> ReverseAsync(int companyId, DeliveryReversalSave save, int userId, CancellationToken ct);

    /// <summary>Avizul acoperit integral de stornari trece in Stornat; intoarce starea lui.</summary>
    Task<SalesDeliveryNoteStatus> MarkReversedAsync(int companyId, long id, int userId, CancellationToken ct);

    /// <summary>Comenzile fara rest devin Inchise, cele inchise cu rest primit inapoi redevin Confirmate; intoarce comenzile schimbate.</summary>
    Task<IReadOnlyList<(long Id, SalesOrderStatus Status)>> SyncOrdersAsync(int companyId, IReadOnlyCollection<long> orderIds, int userId, CancellationToken ct);

    /// <summary>Stornarea in ciorna (refuzul) primeste numarul si trece in Validat (sales.usp_DeliveryNote_ValidateReversal).</summary>
    Task<byte[]> ValidateReversalAsync(int companyId, long id, string number, byte[] rowVersion, int userId, CancellationToken ct);

    /// <summary>Avizele validate trec in Plecat, cu vehiculul, remorca si soferul dati daca nu au altele; intoarce avizele plecate.</summary>
    Task<IReadOnlyList<long>> DispatchAsync(int companyId, IReadOnlyCollection<long> ids, string? vehicleNo, string? trailerNo, string? driverName,
        DateTime dispatchAt, int userId, CancellationToken ct);

    Task<byte[]> ConfirmAsync(int companyId, long id, DateTime deliveredAt, string? receivedByName, int? podAttachmentId,
        IReadOnlyList<DeliveryReceiptLine> lines, byte[] rowVersion, int userId, CancellationToken ct);

    Task<byte[]> SetTransportAsync(int companyId, SetDeliveryNoteTransport transport, int userId, CancellationToken ct);

    Task<IReadOnlyList<UninvoicedDeliveryDto>> GetUninvoicedAsync(int companyId, int? partnerId, DateOnly upToDate, DateOnly today, int userId,
        CancellationToken ct);

    /// <summary>Motivul activ cu codul dat, din tipul dat (de exemplu SUBPRAG, tip 2).</summary>
    Task<int?> FindReasonAsync(byte kind, string code, CancellationToken ct);
}

/// <summary>Cantitatea primita pe o linie la confirmare si motivul diferentei (tip 8).</summary>
public sealed record DeliveryReceiptLine(long LineId, decimal ReceivedQtyBase, int? ReasonId);

// ---------- Cereri ----------

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryNoteView)]
public sealed record GetDeliveryNotes(SalesDeliveryNoteStatus? Status = null, int? PartnerId = null, long? SalesOrderId = null, string? Search = null,
    long? DeliveryOrderId = null, long? DeliveryPlanId = null)
    : IQuery<IReadOnlyList<SalesDeliveryNoteRow>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryNoteView)]
public sealed record GetDeliveryNote(long Id) : IQuery<SalesDeliveryNoteDetail>;

/// <summary>
/// Avizul din comanda (AV-CV, V4 4.4): asistentul alege liniile comenzilor confirmate ale unui client si cantitatile in UM de baza (restul DELIVER, cu
/// toleranta tranzactiei, Nucleu 50045). Pretul, discountul si TVA-ul se copiaza proportional din linia comenzii (V2 regula 8). Un client, un punct de
/// livrare, o gestiune si o moneda (52354). Legaturile DELIVER raman in ciorna pana la validare.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryNoteEdit)]
[Audited("Sales.DeliveryNote.Generate")]
public sealed record GenerateDeliveryNote(int TransactionTypeId, IReadOnlyList<GenerationPick> Picks, DateOnly? DocDate = null)
    : GenerateFromSourcesCommand<SalesDocumentSaved>(TransactionTypeId, Picks);

/// <summary>Un lot ales in ciorna (optional; fara loturi, Stocurile propun FEFO la validare).</summary>
public sealed record SalesDeliveryNoteLotInput(int? LotId, int? SerialId, string? LotCode, DateOnly? ExpiryDate, decimal QtyBase);

/// <summary>
/// O linie de aviz: din comanda (SalesOrderLineId; cantitatea in UM-ul liniei comenzii, pretul copiat) sau manuala (varianta, UM-ul, cantitatea, pretul din
/// motorul de pret sau suprascris cu Sales.Price.Override, discountul).
/// </summary>
public sealed record SalesDeliveryNoteLineInput(long? SalesOrderLineId, int ItemVariantId, int? UomId, decimal Qty, decimal? UnitPrice, decimal? DiscountPct,
    string? CustomerItemCode, IReadOnlyList<SalesDeliveryNoteLotInput>? Lots);

/// <summary>
/// Salveaza ciorna avizului (Id gol = aviz nou; fara comanda cere tranzactia AV-MAN). Liniile se rescriu; cele din comanda isi refac legaturile DELIVER in
/// ciorna. Avizul validat nu se mai modifica (52359).
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryNoteEdit)]
[Audited("Sales.DeliveryNote.Save")]
public sealed record SaveDeliveryNote(long? Id, int? TransactionTypeId, DateOnly DocDate, int PartnerId, int? DeliveryPointId, int? WarehouseId,
    string? CurrencyCode, string? CustomerOrderRef, int? ShippingMethodId, int? CarrierPartnerId, string? VehicleNo, string? TrailerNo, string? DriverName,
    string? DelegateName, string? DelegateIdDocument, short? PackagesCount, decimal? NetWeightKg, decimal? GrossWeightKg, bool PrintValues,
    string? NoteToCustomer, IReadOnlyList<SalesDeliveryNoteLineInput> Lines, byte[]? RowVersion, int? ConsignmentWarehouseId = null)
    : ICommand<SalesDocumentSaved>;

/// <summary>
/// Valideaza avizul intr-o singura tranzactie (V4 3.3): comenzile confirmate fara CreditHold, AdvanceHold sau aprobare in asteptare (52005, 52222), clientul
/// neblocat (52004), creditul la livrare, codurile clientului (52358), datele de transport (52355), numarul fiscal din seria AV, loturile FEFO (S4),
/// miscarile ISSUE_SALE cu consumul rezervarii liniei comenzii, legaturile DELIVER active, comanda inchisa cand nu mai are rest, rezervarea refacuta si
/// LivrareEfectuata cu blocul de contare 418 = 707 + 4428.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryNoteValidate)]
[Audited("Sales.DeliveryNote.Validate")]
public sealed record ValidateDeliveryNote(long Id, byte[] RowVersion) : ICommand<DeliveryNoteState>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryNoteEdit)]
[Audited("Sales.DeliveryNote.Delete")]
public sealed record DeleteDeliveryNote(long Id, byte[] RowVersion) : ICommand<bool>;

/// <summary>
/// Storneaza avizul nefacturat (AV-STO, V4 3.8): liniile alese ale unui singur aviz si cantitatile in UM de baza (implicit tot ce a ramas nefacturat si
/// nestornat; 52016 peste). Marfa intra inapoi in stoc pe aceleasi loturi, la costul iesirii; comanda isi recapata restul si rezervarea; AvizStornat cu
/// blocul de contare invers.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryNoteReverse)]
[Audited("Sales.DeliveryNote.Reverse")]
public sealed record ReverseDeliveryNote(int TransactionTypeId, IReadOnlyList<GenerationPick> Picks, int ReasonId, string? ReasonNote = null,
    DateOnly? DocDate = null) : GenerateFromSourcesCommand<DeliveryNoteState>(TransactionTypeId, Picks);

public sealed class GenerateDeliveryNoteValidator : AbstractValidator<GenerateDeliveryNote>
{
    public GenerateDeliveryNoteValidator()
    {
        RuleFor(x => x.Picks).NotEmpty().WithMessage("Alegeți cel puțin o linie de comandă de livrat.");
        RuleForEach(x => x.Picks).Must(p => p.SourceDocumentType == SalesDocumentTypes.Order && p.SourceLineId is not null && p.Qty is > 0m)
            .WithMessage("Avizul preia linii de comandă, cu cantitate pozitivă.");
    }
}

public sealed class SaveDeliveryNoteValidator : AbstractValidator<SaveDeliveryNote>
{
    public SaveDeliveryNoteValidator()
    {
        RuleFor(x => x.PartnerId).GreaterThan(0);
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Avizul are cel puțin o linie.");
        RuleForEach(x => x.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.Qty).GreaterThan(0m).WithMessage("Cantitatea livrată trebuie să fie pozitivă.");
            l.RuleFor(x => x.UnitPrice).GreaterThanOrEqualTo(0m).When(x => x.UnitPrice is not null);
            l.RuleFor(x => x.DiscountPct).InclusiveBetween(0m, 100m).When(x => x.DiscountPct is not null);
            l.RuleFor(x => x.CustomerItemCode).MaximumLength(50);
            l.RuleForEach(x => x.Lots).Must(t => t.QtyBase > 0m).WithMessage("Cantitatea pe lot trebuie să fie pozitivă.");
        });
        RuleFor(x => x.CustomerOrderRef).MaximumLength(50);
        RuleFor(x => x.VehicleNo).MaximumLength(15);
        RuleFor(x => x.TrailerNo).MaximumLength(15);
        RuleFor(x => x.DriverName).MaximumLength(100);
        RuleFor(x => x.DelegateName).MaximumLength(100);
        RuleFor(x => x.DelegateIdDocument).MaximumLength(30);
        RuleFor(x => x.NoteToCustomer).MaximumLength(1000);
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

public sealed class ReverseDeliveryNoteValidator : AbstractValidator<ReverseDeliveryNote>
{
    public ReverseDeliveryNoteValidator()
    {
        RuleFor(x => x.Picks).NotEmpty().WithMessage("Alegeți liniile avizului de stornat.");
        RuleForEach(x => x.Picks).Must(p => p.SourceDocumentType == SalesDocumentTypes.DeliveryNote && p.SourceLineId is not null && p.Qty is > 0m)
            .WithMessage("Stornarea preia linii de aviz, cu cantitate pozitivă.");
        RuleFor(x => x.Picks).Must(p => p.Select(x => x.SourceDocumentId).Distinct().Count() <= 1).WithMessage("Se stornează un singur aviz o dată.");
        RuleFor(x => x.ReasonId).GreaterThan(0).WithMessage("Alegeți motivul stornării.");
        RuleFor(x => x.ReasonNote).MaximumLength(500);
    }
}

internal static class DeliveryNoteErrors
{
    public static ErpException NotFound() => new(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Avizul nu există sau nu este în portofoliul dumneavoastră.");

    public static ErpException Locked() => new(ErpErrorKind.Conflict, "SALES_DN_VALIDATED_LOCKED", "Avizul validat nu se mai modifică; stornați-l.");

    public static ErpException Mixed(string message) => new(ErpErrorKind.Validation, "SALES_DN_MIXED_CUSTOMERS", message);

    public static ErpException InvoiceDelivery() =>
        new(ErpErrorKind.Conflict, "SALES_DN_INVOICE_DELIVERY", "Avizul intern al facturii cu livrare se modifică, se validează și se șterge din factură.");

    public static DocumentRef Ref(long id) => new(SalesDocumentTypes.Module, SalesDocumentTypes.DeliveryNote, id);
}
