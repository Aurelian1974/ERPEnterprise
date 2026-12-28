using Erp.Core.Contracts;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Orders;

// Vanzari V3.2 (02.03, V3 3.4–3.6, 3.9, 4.4, 4.7–4.8): comanda de la client, manuala (CV-MAN) sau din oferta (CV-OV), confirmarea cu verificarile, creditul,
// avansul, data promisa si rezervarea ferma pe orizont (S5), reviziile comenzii confirmate, inchiderea restului unei linii, anularea si cererea deschisa.

/// <summary>O livrare ceruta: data, cantitatea in UM liniei si, optional, data promisa scrisa de mana (cere Sales.Order.PromiseOverride daca e mai devreme decat calculul).</summary>
public sealed record SalesOrderScheduleInput(DateOnly RequestedDate, decimal Qty, DateOnly? PromisedDate = null);

/// <summary>
/// O linie a comenzii: articolul (varianta si UM-ul; gol = UM-ul de comanda din catalogul clientului, altfel cel de baza), cantitatea, pretul scris sau
/// discountul, gestiunea liniei (gol = cea din antet), durata minima de valabilitate ceruta, linia ofertei sursa si livrarile (goale = una la data ceruta).
/// </summary>
public sealed record SalesOrderLineInput(short? LineNo, QuoteLineKind Kind, int? ItemVariantId, int? UomId, decimal? Qty, string? Description, decimal? UnitPrice,
    decimal ManualDiscountPct, int? WarehouseId, short? MinShelfLifeDays, long? QuoteLineId, IReadOnlyList<SalesOrderScheduleInput>? Schedules);

/// <summary>
/// Salveaza ciorna comenzii (V3 3.4, 3.6): conditiile goale se propun din conditiile clientului (V1), lista si pretul din motorul de pret (V2); liniile
/// preluate din oferta pastreaza pretul ofertei (V2 regula 8). Dupa confirmare comanda se schimba doar prin revizie (52201).
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderEdit)]
[Audited("Sales.Order.Save")]
public sealed record SaveSalesOrder(long? Id, int? TransactionTypeId, DateOnly DocDate, int PartnerId, int? DeliveryPointId, int? SalesAgentId, int? SalesChannelId,
    string? CustomerOrderRef, DateOnly? CustomerOrderDate, string? CurrencyCode, int? PriceListId, short? PaymentTermDays, int? PaymentMethodId,
    int? ShippingMethodId, string? Incoterm, string? IncotermPlace, int? WarehouseId, DateOnly? RequestedDate, bool? AllowPartialDelivery,
    byte? ReservationPriority, decimal? AdvancePct, string? NoteToCustomer, string? NoteToWarehouse, string? InternalNote, IReadOnlyList<SalesOrderLineInput> Lines,
    byte[]? RowVersion) : ICommand<SalesDocumentSaved>;

/// <summary>
/// Comanda din oferta (CV-OV, V3 4.4): oferta trimisa si valabila sau acceptata (cadrul doar acceptat, 52206; expirata 52200); liniile acceptate cu
/// cantitatile acceptate (fara acceptare: liniile principale, fara optionale), livrarile si preturile copiate. Ciorna rezultata se confirma ca oricare.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderEdit)]
[Audited("Sales.Order.FromQuote")]
public sealed record CreateSalesOrderFromQuote(long QuoteId, int? TransactionTypeId, string? CustomerOrderRef, DateOnly? CustomerOrderDate, int? DeliveryPointId)
    : ICommand<SalesDocumentSaved>;

/// <summary>Sterge o ciorna nenumerotata (V3 3.5).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderEdit)]
[Audited("Sales.Order.Delete")]
public sealed record DeleteSalesOrder(long Id, byte[] RowVersion) : ICommand<bool>;

/// <summary>
/// Confirma comanda (V3 3.5, 4.4): referinta clientului (52207, 52208), clientul (52001, 52004), preturile (52226), creditul (CreditHold), avansul
/// (AdvanceHold), data promisa pe livrari (52218) si rezervarea ferma pe orizont, atomic, in tranzactia comenzii (V3-A13).
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderConfirm)]
[Audited("Sales.Order.Confirm")]
public sealed record ConfirmSalesOrder(long Id, byte[] RowVersion) : ICommand<SalesOrderConfirmation>;

/// <summary>
/// Revizia comenzii confirmate (V3 3.7, 4.7): instantaneul versiunii anterioare, Revision + 1, data promisa si rezervarea recalculate, preturile liniilor
/// pastrate neschimbate. Clientul, moneda si gestiunea nu se schimba (52214); fara motiv: 52223.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderEdit)]
[Audited("Sales.Order.Revise")]
public sealed record ReviseSalesOrder(long Id, string Reason, SaveSalesOrder Order) : ICommand<SalesOrderConfirmation>;

/// <summary>Inchide restul liniilor date (toate, daca lipsesc) cu motiv de tip 2 (V3 4.8); rezervarea se elibereaza; fara rest, comanda se inchide.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderCloseLine)]
[Audited("Sales.Order.CloseLines")]
public sealed record CloseSalesOrderLines(long Id, IReadOnlyList<long>? LineIds, int ReasonId, byte[] RowVersion) : ICommand<SalesOrderState>;

/// <summary>Redeschide o linie inchisa manual; comanda inchisa revine in Confirmata, iar rezervarea se reface.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderCloseLine)]
[Audited("Sales.Order.ReopenLine")]
public sealed record ReopenSalesOrderLine(long Id, long LineId, byte[] RowVersion) : ICommand<SalesOrderState>;

/// <summary>
/// Anuleaza comanda (V3 4.8), cu motiv de tip 7: din ciorna libera; din Confirmata doar fara legaturi in aval (52216). Rezervarile se elibereaza.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderCancel)]
[Audited("Sales.Order.Cancel")]
public sealed record CancelSalesOrder(long Id, int ReasonId, string? Note, byte[] RowVersion) : ICommand<SalesOrderState>;

/// <summary>Jobul zilnic al unei firme (V3 3.9, ReserveHorizon la 06:00): rezerva ferm livrarile intrate in orizont. Rulat in contextul de sistem.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderConfirm)]
public sealed record ReserveHorizon(DateOnly Today) : ICommand<int>;

/// <summary>Reverifica creditul comenzilor clientului cu CreditHold (V3 5.2, la FacturaAchitata sau manual) si ridica semnul unde verificarea trece.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderConfirm)]
[Audited("Sales.Order.RecheckCredit")]
public sealed record RecheckCreditHolds(int PartnerId) : ICommand<int>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderView)]
public sealed record GetSalesOrders(SalesOrderStatus? Status = null, int? PartnerId = null, int? SalesAgentId = null, string? Search = null,
    bool OnlyHolds = false, SalesOrderAttention? Attention = null) : IQuery<IReadOnlyList<SalesOrderRow>>;

/// <summary>Vederile cu contor ale listei de comenzi (macheta v3-04), in ordinea cardurilor; conditiile lor stau in sales.usp_SalesOrder_Counters.</summary>
public enum SalesOrderCounter : byte
{
    Open = 1,
    AtRisk = 2,
    Late = 3,
    Drafts = 4,
    ToApprove = 5,
    Holds = 6,
}

/// <summary>Contoarele din capul listei de comenzi (V3 11), din toate comenzile vizibile utilizatorului; vederea e un <see cref="SalesOrderCounter"/>.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderView)]
public sealed record GetSalesOrderCounters : IQuery<IReadOnlyList<ListCounter>>;

/// <summary>Vederile de atentie ale listei (V3 11, macheta v3-04): livrari in risc (acoperirea de azi e dupa data promisa) sau intarziate (data promisa trecuta).</summary>
public enum SalesOrderAttention : byte
{
    AtRisk = 1,
    Late = 2,
}

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderView)]
public sealed record GetSalesOrder(long Id) : IQuery<SalesOrderDetail>;

/// <summary>Data promisa a unei linii (macheta v3-06): pe fiecare livrare, ce e disponibil la data ceruta, ce lipseste, data acoperirii si impartirea propusa.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderView)]
public sealed record GetSalesOrderLinePromise(long Id, long LineId) : IQuery<SalesOrderLinePromiseDto>;

/// <summary>Cantitatile sunt in UM liniei; AvailableQty = ce acopera disponibilul la data ceruta, ShortQty = restul; Split = propunerea (gol = fara).</summary>
public sealed record SalesOrderSchedulePromiseDto(long ScheduleId, short Seq, DateOnly RequestedDate, decimal Qty, decimal AvailableQty, decimal ShortQty,
    DateOnly? CoveredOn, DateOnly? PromisedDate, DateOnly? PromiseRiskDate, IReadOnlyList<PromiseSplitPart> Split);

public sealed record PromiseSplitPart(DateOnly Date, decimal Qty);

/// <summary>HasStockData false: articol nestocabil, Stocurile inactive sau fara proiectat (data promisa = data ceruta).</summary>
public sealed record SalesOrderLinePromiseDto(long LineId, int WarehouseId, short PickLeadDays, short PromiseHorizonDays, bool HasStockData,
    IReadOnlyList<SalesOrderSchedulePromiseDto> Schedules);

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderView)]
public sealed record GetSalesOrderRevisions(long Id) : IQuery<IReadOnlyList<SalesRevisionRow>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderView)]
public sealed record GetSalesOrderRevisionSnapshot(long Id, short Revision) : IQuery<string>;

// ---------- DTO-uri ----------

public sealed record SalesOrderState(long Id, string? Number, SalesOrderStatus Status, short Revision, byte[] RowVersion);

/// <summary>Rezultatul confirmarii sau al reviziei: starea, semnele si avertizarile (credit in modul avertizare, data promisa dupa cea ceruta).</summary>
public sealed record SalesOrderConfirmation(long Id, string? Number, SalesOrderStatus Status, short Revision, byte[] RowVersion, bool CreditHold,
    bool AdvanceHold, IReadOnlyList<string> Warnings);

public sealed record SalesOrderRow(long Id, string? Number, DateOnly DocDate, int PartnerId, string PartnerName, int? SalesAgentId, string? SalesAgentName,
    string? CustomerOrderRef, string CurrencyCode, decimal NetAmount, decimal TotalAmount, SalesOrderStatus Status, short Revision, bool CreditHold,
    bool AdvanceHold, bool ApprovalHold, DateOnly? FirstPromisedDate, bool IsFullyReserved, string TransactionCode, bool AtRisk, bool IsLate);

public sealed record SalesOrderHeaderDto(long Id, string? Number, DateOnly DocDate, int TransactionTypeId, string TransactionCode, long? SourceQuoteId,
    string? SourceQuoteNumber, int PartnerId, string PartnerName, int? DeliveryPointId, int? PayerPartnerId, int? SalesAgentId, string? SalesAgentName,
    int? SalesChannelId, string? CustomerOrderRef, DateOnly? CustomerOrderDate, string CurrencyCode, decimal ExchangeRate, int? PriceListId,
    string? PriceListCode, DateOnly PriceDate, short PaymentTermDays, int? PaymentMethodId, int? ShippingMethodId, string? Incoterm, string? IncotermPlace,
    int WarehouseId, DateOnly? RequestedDate, bool AllowPartialDelivery, byte ReservationPriority, decimal AdvancePct, decimal AdvanceAmount, bool AdvanceHold,
    bool CreditHold, CreditHoldReason? CreditHoldReason, SalesOrderStatus Status, short Revision, decimal ListAmount, decimal DiscountAmount, decimal NetAmount,
    decimal VatAmount, decimal TotalAmount, decimal NetAmountRon, decimal TotalAmountRon, decimal? ApprovedNetAmountRon, long? ApprovalSourceQuoteId,
    DateTime? ConfirmedAt, string? NoteToCustomer, string? NoteToWarehouse, string? InternalNote, DateTime? ClosedAt, DateTime? CancelledAt, int? CancelReasonId,
    string? CancelNote, bool ApprovalHold, byte? RequiredApprovalLevel, long? ImportMessageId, DateTime? AdvanceReleasedAt, int CreatedBy, string CreatedByName,
    byte[] RowVersion);

public sealed record SalesOrderScheduleDto(long Id, short Seq, DateOnly RequestedDate, decimal Qty, decimal QtyBase, DateOnly? PromisedDate, bool IsPromiseManual,
    DateOnly? PromiseRiskDate, bool IsInReservationHorizon);

public sealed record SalesOrderLineDto(long Id, short LineNo, QuoteLineKind Kind, int? ItemVariantId, string? VariantCode, string? VariantName, bool IsStockable,
    int? UomId, string? UomCode, decimal? Qty, decimal? QtyBase, string? Description, decimal? ListPrice, decimal? UnitPrice, decimal ManualDiscountPct,
    bool IsPriceOverridden, int? VatRateId, decimal? VatPercent, decimal NetAmount, decimal VatAmount, int? WarehouseId, long? QuoteLineId,
    string? CustomerItemCode, short? MinShelfLifeDays, decimal ClosedQtyBase, int? ClosedReasonId, decimal DeliveredQtyBase, decimal ReversedQtyBase,
    decimal DraftDeliveryQtyBase, decimal PreparingQtyBase, IReadOnlyList<SalesOrderScheduleDto> Schedules)
{
    /// <summary>Restul deschis in UM de baza (V3 3.9, V4 3.3): cantitatea minus partea inchisa manual si livrarea neta (avize validate minus stornari).</summary>
    public decimal OpenQtyBase => Math.Max(0m, (QtyBase ?? 0m) - ClosedQtyBase - DeliveredQtyBase);
}

public sealed record SalesOrderDetail(SalesOrderHeaderDto Header, IReadOnlyList<SalesOrderLineDto> Lines);

// ---------- Ce scrie aplicatia in baza ----------

public sealed record OrderScheduleSave(short Seq, DateOnly RequestedDate, decimal Qty, decimal QtyBase, DateOnly? PromisedDate, bool IsPromiseManual);

public sealed record OrderLineSave(short LineNo, QuoteLineKind LineKind, int? ItemVariantId, int? UomId, decimal? Qty, decimal? QtyBase, string? Description,
    decimal? ListPrice, int? PriceListId, long? PriceListLineId, decimal? UnitPrice, decimal ManualDiscountPct, bool IsPriceOverridden, int? VatRateId,
    decimal? VatPercent, decimal NetAmount, decimal VatAmount, int? WarehouseId, long? QuoteLineId, string? CustomerItemCode, short? MinShelfLifeDays,
    IReadOnlyList<OrderScheduleSave> Schedules);

public sealed record OrderTotals(decimal ListAmount, decimal DiscountAmount, decimal NetAmount, decimal VatAmount, decimal TotalAmount, decimal NetAmountRon,
    decimal TotalAmountRon);

public sealed record OrderSave(long? Id, int TransactionTypeId, long? SourceQuoteId, DateOnly DocDate, int PartnerId, int? DeliveryPointId, int? PayerPartnerId,
    int? SalesAgentId, int? SalesChannelId, string? CustomerOrderRef, DateOnly? CustomerOrderDate, string CurrencyCode, decimal ExchangeRate, int? PriceListId,
    DateOnly PriceDate, short PaymentTermDays, int? PaymentMethodId, int? ShippingMethodId, string? Incoterm, string? IncotermPlace, int WarehouseId,
    DateOnly? RequestedDate, bool AllowPartialDelivery, byte ReservationPriority, decimal AdvancePct, string? NoteToCustomer, string? NoteToWarehouse,
    string? InternalNote, OrderTotals Totals, IReadOnlyList<OrderLineSave> Lines, byte[]? RowVersion);

/// <summary>Setarile comenzilor ale firmei si conditiile clientului care nu sunt in EffectiveCustomerTerms (prioritatea, avansul cerut).</summary>
public sealed record OrderSettings(bool ReserveOnConfirm, short ReservationExpiryDays, short ReservationHorizonDays, short PromiseHorizonDays, short PickLeadDays,
    byte PromiseMode, byte DuplicateCustomerRefAction, bool RequiresCustomerOrderRef, byte CustomerReservationPriority, decimal? CustomerRequiredAdvancePct,
    byte OrderConfirmationSendMode, bool AutoProformaOnAdvance, decimal NewCustomerAdvancePct, bool ImportAutoConfirm, decimal ImportPriceTolerancePct,
    short ProformaDueDays, bool IsNewCustomer, int UnresolvedImportLines);

/// <summary>Ce se scrie la confirmare (si la revizie) pe o livrare: data promisa, data de risc si semnul de orizont.</summary>
public sealed record OrderSchedulePromise(long ScheduleId, DateOnly? PromisedDate, bool IsPromiseManual, DateOnly? PromiseRiskDate, bool IsInReservationHorizon);

/// <summary>Rezultatul verificarilor de confirmare, scris de usp_SalesOrder_Confirm.</summary>
public sealed record OrderConfirmWrite(string? Number, bool CreditHold, CreditHoldReason? CreditHoldReason, decimal? AdvancePct, decimal AdvanceAmount, bool AdvanceHold,
    decimal ApprovedNetAmountRon, long? ApprovalSourceQuoteId, IReadOnlyList<OrderSchedulePromise> Schedules);

/// <summary>Accesul la date al comenzilor (sales.usp_SalesOrder_*).</summary>
public interface ISalesOrderStore
{
    Task<OrderSettings> LoadSettingsAsync(int companyId, int partnerId, CancellationToken ct, long? orderId = null);

    Task<(long Id, byte[] RowVersion)> SaveAsync(int companyId, OrderSave order, int userId, DateOnly today, CancellationToken ct);

    Task<SalesOrderDetail?> GetAsync(int companyId, long id, int userId, DateOnly today, CancellationToken ct);

    Task<IReadOnlyList<SalesOrderRow>> ListAsync(int companyId, GetSalesOrders query, int userId, DateOnly today, CancellationToken ct);

    /// <summary>Contoarele vederilor, din toate documentele vizibile utilizatorului (R258).</summary>
    Task<IReadOnlyList<ListCounter>> CountersAsync(int companyId, int userId, DateOnly today, CancellationToken ct);

    Task DeleteAsync(int companyId, long id, byte[] rowVersion, CancellationToken ct);

    /// <summary>Numarul comenzilor neanulate ale clientului cu aceeasi referinta (comparatie exacta, cu majuscule; V3-A15), fara comanda data.</summary>
    Task<int> CountCustomerRefAsync(int companyId, int partnerId, string customerOrderRef, long exceptOrderId, CancellationToken ct);

    Task<SalesOrderState> ConfirmAsync(int companyId, long id, OrderConfirmWrite write, byte[] rowVersion, int userId, CancellationToken ct);

    Task<SalesOrderState> ReviseAsync(int companyId, long id, string reason, OrderSave order, int userId, DateOnly today, CancellationToken ct);

    /// <summary>Datele promise si orizontul livrarilor (dupa revizie sau la jobul de orizont), fara schimbarea starii.</summary>
    Task SetPromisesAsync(int companyId, long id, IReadOnlyList<OrderSchedulePromise> schedules, CancellationToken ct);

    Task<SalesOrderState> CloseLinesAsync(int companyId, long id, IReadOnlyList<long>? lineIds, int reasonId, byte[] rowVersion, int userId, CancellationToken ct);

    Task<SalesOrderState> ReopenLineAsync(int companyId, long id, long lineId, byte[] rowVersion, int userId, CancellationToken ct);

    Task<SalesOrderState> CancelAsync(int companyId, CancelSalesOrder cancel, int userId, CancellationToken ct);

    Task<SalesOrderState> SetCreditHoldAsync(int companyId, long id, bool hold, CreditHoldReason? reason, int userId, CancellationToken ct);

    Task<SalesOrderState> ReleaseAdvanceAsync(int companyId, long id, string reason, byte[] rowVersion, int userId, CancellationToken ct);

    /// <summary>Comenzile confirmate cu livrari deschise intrate in orizont (RequestedDate pana la data data) si nemarcate inca.</summary>
    Task<IReadOnlyList<long>> HorizonCandidatesAsync(int companyId, DateOnly until, CancellationToken ct);

    /// <summary>Comenzile confirmate cu livrari deschise (recalcularea datei de risc, V3.5).</summary>
    Task<IReadOnlyList<long>> OpenOrdersAsync(int companyId, CancellationToken ct);

    /// <summary>Comenzile confirmate ale clientului cu CreditHold.</summary>
    Task<IReadOnlyList<long>> CreditHoldOrdersAsync(int companyId, int partnerId, CancellationToken ct);

    Task<IReadOnlyList<SalesRevisionRow>> ListRevisionsAsync(int companyId, long id, CancellationToken ct);

    Task<string?> GetRevisionSnapshotAsync(int companyId, long id, short revision, CancellationToken ct);

    /// <summary>Codul motivului (evenimentul ComandaVanzareAnulata).</summary>
    Task<string?> ReasonCodeAsync(int companyId, int reasonId, CancellationToken ct);
}

// ---------- Validari ----------

internal sealed class SaveSalesOrderValidator : AbstractValidator<SaveSalesOrder>
{
    public SaveSalesOrderValidator()
    {
        RuleFor(x => x.PartnerId).GreaterThan(0).WithMessage("Alegeți clientul.");
        RuleFor(x => x.CustomerOrderRef).MaximumLength(50).WithMessage("Referința comenzii clientului are cel mult 50 de caractere.");
        RuleFor(x => x.CurrencyCode).Length(3).When(x => x.CurrencyCode is not null).WithMessage("Moneda are 3 litere.");
        RuleFor(x => x.PaymentTermDays).InclusiveBetween((short)0, (short)365).When(x => x.PaymentTermDays is not null)
            .WithMessage("Termenul de plată este între 0 și 365 de zile.");
        RuleFor(x => x.Incoterm).Length(3).When(x => x.Incoterm is not null).WithMessage("Codul Incoterm are 3 litere.");
        RuleFor(x => x.IncotermPlace).MaximumLength(100);
        RuleFor(x => x.ReservationPriority).InclusiveBetween((byte)1, (byte)9).When(x => x.ReservationPriority is not null)
            .WithMessage("Prioritatea rezervării este între 1 și 9.");
        RuleFor(x => x.AdvancePct).InclusiveBetween(0m, 100m).When(x => x.AdvancePct is not null).WithMessage("Avansul este între 0 și 100 %.");
        RuleFor(x => x.NoteToCustomer).MaximumLength(1000);
        RuleFor(x => x.NoteToWarehouse).MaximumLength(1000);
        RuleFor(x => x.InternalNote).MaximumLength(1000);
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Comanda trebuie să aibă cel puțin o linie.");
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.Kind).IsInEnum();
            line.RuleFor(l => l.ItemVariantId).NotNull().GreaterThan(0).When(l => l.Kind == QuoteLineKind.Item).WithMessage("Alegeți articolul liniei.");
            line.RuleFor(l => l.Qty).NotNull().GreaterThan(0m).When(l => l.Kind == QuoteLineKind.Item).WithMessage("Cantitatea trebuie să fie pozitivă.");
            line.RuleFor(l => l.Description).NotEmpty().When(l => l.Kind == QuoteLineKind.Text).WithMessage("Linia de text are nevoie de text.");
            line.RuleFor(l => l.Description).MaximumLength(1000);
            line.RuleFor(l => l.UnitPrice).GreaterThanOrEqualTo(0m).When(l => l.UnitPrice is not null).WithMessage("Prețul nu poate fi negativ.");
            line.RuleFor(l => l.ManualDiscountPct).InclusiveBetween(0m, 100m).WithMessage("Discountul este între 0 și 100 %.");
            line.RuleFor(l => l.MinShelfLifeDays).GreaterThanOrEqualTo((short)0).When(l => l.MinShelfLifeDays is not null);
            line.RuleForEach(l => l.Schedules).ChildRules(s => s.RuleFor(x => x.Qty).GreaterThan(0m).WithMessage("Cantitatea unei livrări trebuie să fie pozitivă."));
        });
    }
}

internal sealed class ReviseSalesOrderValidator : AbstractValidator<ReviseSalesOrder>
{
    public ReviseSalesOrderValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500).WithMessage("Motivul reviziei este obligatoriu (cel mult 500 de caractere).");
        RuleFor(x => x.Order).SetValidator(new SaveSalesOrderValidator());
    }
}

internal sealed class CreateSalesOrderFromQuoteValidator : AbstractValidator<CreateSalesOrderFromQuote>
{
    public CreateSalesOrderFromQuoteValidator() => RuleFor(x => x.CustomerOrderRef).MaximumLength(50);
}

internal sealed class CancelSalesOrderValidator : AbstractValidator<CancelSalesOrder>
{
    public CancelSalesOrderValidator() => RuleFor(x => x.Note).MaximumLength(500);
}
