using Erp.Core.Contracts;
using Erp.Purchasing.Application.Import;
using Erp.Purchasing.Application.Suppliers;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Orders;

// Comanda la furnizor (02.04, A3 3–4): modelul de citire, comenzile si interogarile, accesul la date. Handlerele sunt in PurchaseOrderHandlers.cs.

/// <summary>Tipul de document al regulilor de aprobare pentru comenzi (A2 3.2).</summary>
public static class ApprovalDocumentTypes
{
    public const string PurchaseOrder = "PurchaseOrder";
}

/// <summary>Vederile listei de comenzi (A3 4.5).</summary>
public enum OrderListView : byte
{
    ToApprove = 1,
    ToSend = 2,
    Unconfirmed = 3,
    DueThisWeek = 4,
    Overdue = 5,
    ReceivedNotInvoiced = 6,
    All = 7,

    /// <summary>Așteptate până azi, cu cele întârziate („Recepții de azi”, A4 4.1).</summary>
    DueByToday = 8,

    /// <summary>În lucru: nici ciorne, nici închise, nici anulate.</summary>
    Open = 9,
}

public sealed record PurchaseOrderRow(long Id, string? Number, DateOnly DocDate, int PartnerId, string PartnerName, int BuyerUserId, string CurrencyCode,
    PurchaseOrderStatus Status, short Revision, bool ConfirmationRequired, decimal NetAmount, decimal NetAmountRon, decimal TotalAmount, DateTime? SentAt,
    byte RequiredLevel, byte CurrentLevel, DateOnly? NextExpectedDate, decimal ReceivedPct, decimal InvoicedPct, bool IsOverdue, byte[] RowVersion);

public sealed record PurchaseOrderHeaderDto(long Id, string? Number, DateOnly DocDate, int TransactionTypeId, string TransactionCode, int PartnerId, string PartnerName,
    int BuyerUserId, string BuyerName, string CurrencyCode, short PaymentTermDays, decimal AdvancePct, string? Incoterm, string? IncotermPlace, string? TransportModeCode,
    int? DeliveryWarehouseId, DateOnly RequestedDate, DateOnly DeliveryDate, string? SupplierEmail, string Language, string? NoteToSupplier, string? InternalNote, PurchaseOrderStatus Status,
    short Revision, bool ConfirmationRequired, string? SupplierConfirmationRef, DateTime? ConfirmedAt, decimal NetAmount, decimal VatAmount, decimal TotalAmount,
    decimal NetAmountRon, decimal? ApprovedNetAmountRon, byte RequiredLevel, byte CurrentLevel, DateTime? SubmittedAt, int? SubmittedBy, DateTime? SentAt, int? SentBy,
    DateTime? ClosedAt, DateTime? CancelledAt, string? CancelReason, int CreatedBy, byte[] RowVersion);

/// <summary>O livrare a liniei; ReceivedQty (in UM a liniei) e repartizata in ordinea datelor din cantitatea primita pe linie (A3 2, regula 2).</summary>
public sealed record PurchaseOrderScheduleDto(long Id, short Seq, DateOnly RequestedDate, decimal Qty, DateOnly? ConfirmedDate, decimal? ConfirmedQty, DateOnly ExpectedDate,
    bool IsOpen, decimal ReceivedQty);

public sealed record PurchaseOrderLineDto(long Id, short LineNumber, int ItemVariantId, string VariantCode, string VariantName, int UomId, string UomCode, decimal Qty,
    decimal QtyBase, decimal UnitPrice, decimal DiscountPct, OrderPriceSource PriceSource, int? PriceListLineId, decimal? ProposedUnitPrice, string? PriceReason, int VatRateId,
    decimal VatPercent, decimal NetAmount, string? SupplierItemCode, int? CostCenterId, int? ProjectId, decimal? ConfirmedUnitPrice, OrderLineConfirmation ConfirmationState,
    bool IsClosed, decimal ReceivedQty, decimal InvoicedQty, decimal ClosedQty, IReadOnlyList<PurchaseOrderScheduleDto> Schedules);

public sealed record PurchaseOrderApprovalDto(long Id, byte Level, int UserId, string UserName, ApprovalDecision Decision, DateTime DecidedAt, string? Comment);

public sealed record PurchaseOrderDetail(PurchaseOrderHeaderDto Header, IReadOnlyList<PurchaseOrderLineDto> Lines, IReadOnlyList<PurchaseOrderApprovalDto> Approvals);

/// <summary>Rezultatul trimiterii spre aprobare: starea (Aprobata daca nu s-a atins niciun prag) si nivelul cerut.</summary>
public sealed record PurchaseOrderSubmitted(long Id, string Number, PurchaseOrderStatus Status, byte RequiredLevel, byte CurrentLevel, decimal NetAmountRon, int PartnerId,
    byte[] RowVersion);

/// <summary>Rezultatul unei decizii de aprobare; LevelDone = nivelul curent s-a incheiat (cu MinApprovers > 1 pot fi nevoie de mai multi).</summary>
public sealed record ApprovalDecided(long DocumentId, string Number, PurchaseOrderStatus Status, byte CurrentLevel, byte RequiredLevel, bool LevelDone, int PartnerId,
    bool RevisionApproved, short Revision, byte[] RowVersion);

/// <summary>Rezultatul trimiterii catre furnizor: starea (Confirmata daca trimiterea tine loc de confirmare), revizia si datele evenimentului.</summary>
public sealed record PurchaseOrderSent(long Id, string Number, PurchaseOrderStatus Status, short Revision, int PartnerId, string CurrencyCode, decimal NetAmount,
    decimal NetAmountRon, int? DeliveryWarehouseId, byte[] RowVersion);

public sealed record PurchaseOrderWithdrawn(long Id, string? Number, PurchaseOrderStatus Status, byte[] RowVersion);

// ---------- Date pentru completarea liniilor ----------

public sealed record OrderItemKey(int ItemVariantId, int? UomId);

/// <summary>Datele unei perechi varianta–UM (purch.usp_PurchaseOrder_LineData): UM-ul efectiv, factorul spre baza, TVA-ul implicit si catalogul furnizorului.</summary>
public sealed record OrderItemData(int ItemVariantId, int? RequestedUomId, string VariantCode, int ItemId, bool IsStockable, int VatRateId, decimal VatPercent, int UomId,
    decimal? FactorToBase, string? SupplierItemCode, short? LeadTimeDays, decimal? MinOrderQty, decimal? OrderMultiple, int? CatalogUomId, byte? InvoiceLineKind = null,
    bool IsActive = true);

public sealed record OrderSupplierTerms(short PaymentTermDays, string CurrencyCode, short LeadTimeDays, string? Incoterm, string? IncotermPlace, string? TransportModeCode,
    string? OrderEmail, byte OrderChannel, decimal? MinOrderAmount, bool? ConfirmationRequired, bool AutoEmailSupplier, bool IsBlocked, int? BuyerUserId, int? DefaultWarehouseId);

public sealed record OrderSettings(bool ConfirmationRequired, byte SendMode, decimal ReapprovalTolerancePct);

public sealed record OrderLineData(IReadOnlyList<OrderItemData> Items, OrderSupplierTerms? Terms, OrderSettings Settings, IReadOnlyDictionary<int, decimal> VatPercents);

// ---------- Salvare ----------

public sealed record OrderScheduleInput(short Seq, DateOnly RequestedDate, decimal Qty);

/// <summary>
/// O linie de salvat. UomId gol = UM-ul de cumparare al furnizorului; UnitPrice gol = pretul propus de ISupplierPriceProvider; VatRateId gol = cota din articol
/// (alta cota cere Purch.Order.EditVat); Schedules gol = o singura livrare la data ceruta din antet.
/// </summary>
public sealed record OrderLineInput(int ItemVariantId, int? UomId, decimal Qty, decimal? UnitPrice, decimal? DiscountPct, string? PriceReason, int? VatRateId, int? CostCenterId,
    int? ProjectId, IReadOnlyList<OrderScheduleInput>? Schedules, int? LineNumber = null);

public sealed record OrderLineSave(int LineNumber, int ItemVariantId, int UomId, decimal Qty, decimal QtyBase, decimal UnitPrice, decimal DiscountPct, byte PriceSource,
    int? PriceListLineId, decimal? ProposedUnitPrice, string? PriceReason, int VatRateId, decimal NetAmount, string? SupplierItemCode, int? CostCenterId, int? ProjectId,
    IReadOnlyList<OrderScheduleInput> Schedules);

public sealed record OrderSave(long? Id, int? TransactionTypeId, DateOnly DocDate, int PartnerId, int BuyerUserId, string CurrencyCode, short PaymentTermDays, decimal AdvancePct,
    string? Incoterm, string? IncotermPlace, string? TransportModeCode, int? DeliveryWarehouseId, DateOnly RequestedDate, DateOnly DeliveryDate, string? SupplierEmail, string Language,
    string? NoteToSupplier, string? InternalNote, bool ConfirmationRequired, decimal NetAmount, decimal VatAmount, decimal TotalAmount, decimal NetAmountRon,
    IReadOnlyList<OrderLineSave> Lines, byte[]? RowVersion);

// ---------- Reguli de aprobare ----------

public sealed record PurchaseApprovalRuleDto(int Id, byte Level, decimal ThresholdRon, byte Basis, int? CostCenterId, ApproverKind ApproverKind, int? ApproverRoleId,
    string? ApproverRoleName, byte MinApprovers, IReadOnlyList<PurchaseApprovalRuleUserDto> Users);

public sealed record PurchaseApprovalRuleUserDto(int UserId, string UserName);

public sealed record PurchaseApproverRoleDto(int Id, string Name);

/// <summary>Aprobatorii care se pot alege intr-o regula (a2-06): rolurile si utilizatorii activi cu acces la firma.</summary>
public sealed record PurchaseApproverOptionsDto(IReadOnlyList<PurchaseApproverRoleDto> Roles, IReadOnlyList<PurchaseApprovalRuleUserDto> Users);

public sealed record PurchaseApprovalRuleInput(byte Level, decimal ThresholdRon, byte Basis, int? CostCenterId, ApproverKind ApproverKind, int? ApproverRoleId, byte MinApprovers,
    IReadOnlyList<int>? UserIds);

public interface IPurchaseOrderStore
{
    /// <summary>O pagină a registrului de pe ecran (usp_PurchaseOrder_Register): vederea și căutarea se aplică înaintea paginării.</summary>
    Task<CostSourcePage<PurchaseOrderRow>> RegisterAsync(int companyId, OrderListView view, int? partnerId, int? buyerUserId, CostSourceSearch search, DateOnly today,
        CancellationToken ct);

    /// <summary>Contoarele vederilor, din toate comenzile firmei (R258).</summary>
    Task<IReadOnlyList<ListCounter>> CountersAsync(int companyId, DateOnly today, CancellationToken ct);

    /// <summary>Toate comenzile deschise (aprobate, trimise, confirmate) din perioada datei comenzii, pentru raport: citite pe pagini, fara limita ecranului.</summary>
    Task<IReadOnlyList<PurchaseOrderRow>> ListOpenAsync(int companyId, DateOnly? from, DateOnly? to, DateOnly today, CancellationToken ct);

    Task<PurchaseOrderDetail?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<IReadOnlyList<OrderAwardRow>> AwardSnapshotAsync(int companyId, long id, CancellationToken ct);

    Task<OrderLineData> LoadLineDataAsync(int companyId, int partnerId, IReadOnlyCollection<OrderItemKey> items, CancellationToken ct);

    Task<(long Id, byte[] RowVersion)> SaveAsync(int companyId, OrderSave order, int userId, CancellationToken ct);

    Task<PurchaseOrderSubmitted> SubmitAsync(int companyId, long id, string? number, int userId, CancellationToken ct);

    Task<PurchaseOrderWithdrawn> WithdrawAsync(int companyId, long id, string? reason, int userId, CancellationToken ct);

    Task DeleteAsync(int companyId, long id, CancellationToken ct);

    Task<ApprovalDecided> DecideAsync(int companyId, string documentType, long documentId, int userId, ApprovalDecision decision, string? comment, CancellationToken ct);

    Task<PurchaseOrderSent> SendAsync(int companyId, long id, int userId, CancellationToken ct);

    Task<IReadOnlyList<PurchaseSupplyRow>> GetOpenSupplyAsync(int companyId, IReadOnlyCollection<int> itemVariantIds, int? warehouseId, CancellationToken ct);

    Task<IReadOnlyList<PurchaseCommitmentRow>> GetOpenCommitmentsAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct);

    Task<ApprovalPlan> PlanAsync(int companyId, string documentType, long documentId, CancellationToken ct);

    Task<IReadOnlyList<PendingApprovalDto>> ListPendingAsync(int companyId, int userId, CancellationToken ct);

    // A3.2: confirmare, revizii, inchidere, anulare, urmarire.
    Task<ConfirmResult> ConfirmAsync(int companyId, RecordOrderConfirmation confirmation, int userId, CancellationToken ct);

    Task<PurchaseOrderRevised> ReviseAsync(int companyId, long id, string reason, OrderSave order, int userId, CancellationToken ct);

    Task MarkRevisionSentAsync(int companyId, long id, CancellationToken ct);

    Task<PurchaseOrderCancelled> CancelAsync(int companyId, long id, string reason, int userId, CancellationToken ct);

    Task<StateRefresh> RefreshStateAsync(int companyId, long id, int userId, CancellationToken ct);

    /// <summary>Vina restului inchis fara receptie (A7 3.8): 1 furnizorul, 2 la cererea noastra, null la redeschidere.</summary>
    Task SetClosedRestFaultAsync(int companyId, long lineId, byte? fault, CancellationToken ct);

    Task<FollowUpResult> FollowUpAsync(int companyId, DateOnly today, CancellationToken ct);

    Task<IReadOnlyList<PurchaseOrderRevisionRow>> ListRevisionsAsync(int companyId, long id, CancellationToken ct);

    Task<string?> GetRevisionSnapshotAsync(int companyId, long id, short revision, CancellationToken ct);

    Task<IReadOnlyList<PurchaseApprovalRuleDto>> ListRulesAsync(int companyId, string documentType, CancellationToken ct);

    Task<int> SaveRulesAsync(int companyId, string documentType, IReadOnlyList<PurchaseApprovalRuleInput> rules, int userId, CancellationToken ct);

    Task<PurchaseApproverOptionsDto> ApproverOptionsAsync(int companyId, CancellationToken ct);
}

/// <summary>PDF-ul comenzii (A3 4.3): codurile noastre si ale furnizorului, cantitati, preturi, datele livrarilor, termene. Implementat in infrastructura (QuestPDF).</summary>
public interface IPurchaseOrderPrinter
{
    byte[] Print(PurchaseOrderDetail order, CompanySnapshotDto company, string? warehouseName);
}

/// <summary>Trimiterea comenzii catre furnizor: starea, PDF-ul, emailul in outbox si evenimentul, in tranzactia comenzii care o apeleaza (A3 4.3).</summary>
public interface IPurchaseOrderSender
{
    Task<PurchaseOrderSent> SendAsync(long orderId, CancellationToken ct);

    /// <summary>Trimite comanda aprobata daca firma a ales trimiterea automata (OrderSendMode = 2) si furnizorul are canal de trimitere; altfel intoarce null.</summary>
    Task<PurchaseOrderSent?> SendIfAutomaticAsync(long orderId, CancellationToken ct);

    /// <summary>Retrimite comanda dupa o revizie: PDF-ul cu mentiunea „Revizia N”, emailul si evenimentul ComandaFurnizorModificata (A3 4.6).</summary>
    Task SendRevisionAsync(long orderId, CancellationToken ct);

    /// <summary>Emailul de anulare catre furnizor (A3 4.7), fara PDF; nimic daca comanda se transmite telefonic.</summary>
    Task SendCancellationAsync(long orderId, string reason, CancellationToken ct);
}

// ---------- Comenzi si interogari ----------

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderView)]
public sealed record SearchPurchaseOrders(OrderListView View = OrderListView.All, int? PartnerId = null, int? BuyerUserId = null, string? Search = null, int Skip = 0,
    int Take = CostSources.DefaultTake) : IQuery<CostSourcePage<PurchaseOrderRow>>, ICostSourceQuery;

internal sealed class SearchPurchaseOrdersValidator : CostSourceValidator<SearchPurchaseOrders>
{
    public SearchPurchaseOrdersValidator() => RuleFor(x => x.View).IsInEnum();
}

/// <summary>Contoarele din capul listei de comenzi și din „Recepții de azi” (A3 4.5, A4 4.1): câte comenzi și ce valoare fără TVA are fiecare vedere, pe monede.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderView)]
public sealed record GetPurchaseOrderCounters : IQuery<IReadOnlyList<ListCounter>>;

/// <summary>Raportul „Comenzi deschise” (A7 10): toate comenzile aprobate, trimise sau confirmate, cu perioada datei comenzii cand e ceruta.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderView)]
public sealed record ListOpenPurchaseOrders(DateOnly? From = null, DateOnly? To = null) : IQuery<IReadOnlyList<PurchaseOrderRow>>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderView)]
public sealed record GetPurchaseOrder(long Id) : IQuery<PurchaseOrderDetail>;

/// <summary>Listarea comenzii (A3 4.3): PDF-ul ei in starea curenta, oricare ar fi starea, fara sa fie trimis sau salvat ca atasament.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderView)]
public sealed record GetPurchaseOrderPdf(long Id) : IQuery<PurchaseOrderPdf>;

public sealed record PurchaseOrderPdf(string FileName, byte[] Content);

/// <summary>
/// Pretul propus pe liniile comenzii in lucru (A3 3.3), cu aceeasi regula ca la salvare (ISupplierPriceProvider: lista cu praguri, apoi ultimul pret),
/// ca formularul sa-l arate inainte de salvare. Cere dreptul de modificare a comenzii, nu pe cel al listelor de preturi. Rezultatul e in ordinea liniilor; null = fara pret.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderManage)]
public sealed record ProposeOrderPrices(int PartnerId, DateOnly Date, string CurrencyCode, IReadOnlyList<OrderPriceRequestLine> Lines) : IQuery<IReadOnlyList<ProposedPrice?>>;

public sealed record OrderPriceRequestLine(int ItemVariantId, int UomId, decimal Qty);

public sealed class ProposeOrderPricesValidator : AbstractValidator<ProposeOrderPrices>
{
    public ProposeOrderPricesValidator()
    {
        RuleFor(x => x.PartnerId).GreaterThan(0);
        RuleFor(x => x.CurrencyCode).Length(3);
        RuleFor(x => x.Lines).Must(l => l.Count <= 500).WithMessage("Cel mult 500 de linii.");
        RuleForEach(x => x.Lines).Must(l => l.ItemVariantId > 0 && l.UomId > 0 && l.Qty > 0).WithMessage("Linie de preț nevalidă.");
    }
}

/// <summary>Valorile fara TVA ale liniilor din formular, inainte de salvare (UI-05), in ordinea lor, cu aceeasi rotunjire ca la salvare.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderManage)]
public sealed record PreviewOrderAmounts(IReadOnlyList<OrderAmountLine> Lines) : IQuery<OrderAmounts>;

public sealed record OrderAmountLine(decimal Qty, decimal UnitPrice, decimal DiscountPct);

/// <summary>Valoarea unei linii e obiect, nu zecimala goala, ca sa circule ca text (NET-25).</summary>
public sealed record OrderLineAmount(decimal NetAmount);

public sealed record OrderAmounts(IReadOnlyList<OrderLineAmount> Lines, decimal NetAmount);

public sealed class PreviewOrderAmountsValidator : AbstractValidator<PreviewOrderAmounts>
{
    public PreviewOrderAmountsValidator()
    {
        RuleFor(x => x.Lines).NotNull();
        RuleForEach(x => x.Lines).Must(l => PreviewLimits.Accepts(l.Qty) && PreviewLimits.Accepts(l.UnitPrice) && l.DiscountPct is >= 0m and <= 100m)
            .WithMessage("Cantitatea, prețul sau reducerea liniei nu sunt valide.");
    }
}

/// <summary>Care dintre preturile confirmate de furnizor cer decizie (peste toleranta firmei), inainte de salvarea confirmarii (A3 4.4).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderManage)]
public sealed record PreviewOrderConfirmation(long OrderId, IReadOnlyList<ConfirmedPriceLine> Lines) : IQuery<IReadOnlyList<ConfirmedPriceCheck>>;

public sealed record ConfirmedPriceLine(long LineId, decimal ConfirmedUnitPrice);

/// <summary>Raspunsul repeta pretul verificat, ca ecranul sa stie daca e pentru textul de acum.</summary>
public sealed record ConfirmedPriceCheck(long LineId, decimal ConfirmedUnitPrice, bool NeedsDecision);

public sealed class PreviewOrderConfirmationValidator : AbstractValidator<PreviewOrderConfirmation>
{
    public PreviewOrderConfirmationValidator()
    {
        RuleFor(x => x.Lines).NotNull();
        RuleForEach(x => x.Lines).Must(l => PreviewLimits.Accepts(l.ConfirmedUnitPrice)).WithMessage("Prețul confirmat nu este valid.");
    }
}

/// <summary>
/// Un rand al instantaneului atribuirii vazut pe comanda CF-OF (A2 3.5.1, decizia 12): linia cererii, oferta aleasa, pretul comparabil ales si cel mai bun,
/// ofertele primite, motivul si decizia. Comanda manuala sau din necesar nu are randuri.
/// </summary>
public sealed record OrderAwardRow(string? RfqNumber, short RfqLineNumber, string? Item, decimal AwardedQty, string? QuotationNumber, string SupplierName,
    decimal ComparablePriceRon, decimal BestComparablePriceRon, string BestSupplierName, byte QuotesReceived, bool IsBest, string? Reason, string DecidedByName,
    DateTime DecidedAt);

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderView)]
public sealed record GetPurchaseOrderAward(long Id) : IQuery<IReadOnlyList<OrderAwardRow>>;

/// <summary>
/// Salveaza (Id gol = noua) o comanda manuala (CF-MAN) in ciorna, cu liniile si livrarile ei; valorile le calculeaza serverul (SP-13) pe preturile propuse
/// de lista furnizorului sau introduse manual (peste toleranta cer motiv, 53204). O comanda aprobata si netrimisa revine in ciorna (A3 3.2).
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderManage)]
[Audited("Purch.PurchaseOrder.Save")]
public sealed record SavePurchaseOrder(long? Id, int PartnerId, DateOnly DocDate, string? CurrencyCode, int? DeliveryWarehouseId, DateOnly? RequestedDate, int? BuyerUserId,
    short? PaymentTermDays, decimal? AdvancePct, string? Incoterm, string? IncotermPlace, string? TransportModeCode, string? SupplierEmail, string? Language,
    string? NoteToSupplier, string? InternalNote, int? TransactionTypeId, IReadOnlyList<OrderLineInput> Lines, byte[]? RowVersion) : ICommand<PurchaseOrderSaved>;

/// <summary>Trimite ciorna spre aprobare: aloca numarul (seria CF) si calculeaza nivelul cerut; sub pragul nivelului 1 comanda se aproba automat.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderManage)]
[Audited("Purch.PurchaseOrder.Submit")]
public sealed record SubmitPurchaseOrder(long Id) : ICommand<PurchaseOrderSubmitted>;

/// <summary>Retrage comanda in ciorna (din „De aprobat” sau „Aprobata”); aprobarile de pana acum se pierd.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderManage)]
[Audited("Purch.PurchaseOrder.Withdraw")]
public sealed record WithdrawPurchaseOrder(long Id, string? Reason) : ICommand<PurchaseOrderWithdrawn>;

/// <summary>Sterge o ciorna nenumerotata; o comanda numerotata se anuleaza (A3.2).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderManage)]
[Audited("Purch.PurchaseOrder.Delete")]
public sealed record DeletePurchaseOrder(long Id) : ICommand<bool>;

/// <summary>
/// Decizia aprobatorului pe nivelul curent (aprobare, returnare, respingere); doar cine e desemnat de regula nivelului o poate da (53103). Aprobatorul nu
/// modifica liniile comenzii. Pipeline-ul cere dreptul de consultare a comenzilor (aprobatorul le vede oricum; aprobarea nu are permisiune proprie, A2 8).
/// La ultimul nivel, cu OrderSendMode = 2 si adresa furnizorului, comanda pleaca imediat.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderView)]
[Audited("Purch.Approval.Decide")]
public sealed record DecidePurchaseApproval(string DocumentType, long DocumentId, ApprovalDecision Decision, string? Comment) : ICommand<ApprovalDecided>;

/// <summary>Trimite comanda aprobata furnizorului: PDF-ul, emailul in outbox (aceeasi tranzactie) si evenimentul ComandaFurnizorEmisa.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderSend)]
[Audited("Purch.PurchaseOrder.Send")]
public sealed record SendPurchaseOrder(long Id) : ICommand<PurchaseOrderSent>;

/// <summary>Documentele care asteapta decizia utilizatorului curent („De rezolvat”).</summary>
[Module(PurchasingModule.Code)]
[AuthenticatedUser]
public sealed record GetPendingApprovals : IQuery<IReadOnlyList<PendingApprovalDto>>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderView)]
public sealed record GetApprovalPlan(long OrderId) : IQuery<ApprovalPlan>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ApprovalManage)]
public sealed record GetApprovalRules(string DocumentType = ApprovalDocumentTypes.PurchaseOrder) : IQuery<IReadOnlyList<PurchaseApprovalRuleDto>>;

/// <summary>Inlocuieste regulile de aprobare ale unui tip de document din firma (a2-06); reguli nevalide: 53106.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ApprovalManage)]
public sealed record GetPurchaseApproverOptions : IQuery<PurchaseApproverOptionsDto>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ApprovalManage)]
[Audited("Purch.ApprovalRule.Save")]
public sealed record SavePurchaseApprovalRules(string DocumentType, IReadOnlyList<PurchaseApprovalRuleInput> Rules) : ICommand<int>;

internal sealed class SavePurchaseOrderValidator : AbstractValidator<SavePurchaseOrder>
{
    public SavePurchaseOrderValidator()
    {
        RuleFor(x => x.PartnerId).GreaterThan(0).WithMessage("Alegeți furnizorul.");
        RuleFor(x => x.DeliveryWarehouseId).GreaterThan(0).When(x => x.DeliveryWarehouseId is not null).WithMessage("Gestiunea de livrare nu este validă.");
        RuleFor(x => x.CurrencyCode).Length(3).When(x => x.CurrencyCode is not null).WithMessage("Moneda are trei litere.");
        RuleFor(x => x.AdvancePct).InclusiveBetween(0m, 100m).When(x => x.AdvancePct is not null).WithMessage("Avansul este între 0 și 100%.");
        RuleFor(x => x.PaymentTermDays).GreaterThanOrEqualTo((short)0).When(x => x.PaymentTermDays is not null).WithMessage("Termenul de plată nu poate fi negativ.");
        RuleFor(x => x.Language).Must(l => l is "ro" or "en").When(x => x.Language is not null).WithMessage("Limba comenzii este ro sau en.");
        RuleFor(x => x.SupplierEmail).OptionalEmail();
        RuleFor(x => x.NoteToSupplier).MaximumLength(1000).WithMessage("Nota către furnizor are cel mult 1000 de caractere.");
        RuleFor(x => x.InternalNote).MaximumLength(1000).WithMessage("Nota internă are cel mult 1000 de caractere.");
        RuleFor(x => x.RequestedDate).Must((c, d) => d is null || d >= c.DocDate).WithMessage("Data cerută nu poate fi înaintea datei comenzii.");
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Comanda trebuie să aibă cel puțin o linie.");
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.ItemVariantId).GreaterThan(0).WithMessage("Alegeți varianta articolului.");
            line.RuleFor(l => l.Qty).GreaterThan(0m).WithMessage("Cantitatea trebuie să fie pozitivă.");
            line.RuleFor(l => l.UnitPrice).GreaterThanOrEqualTo(0m).When(l => l.UnitPrice is not null).WithMessage("Prețul nu poate fi negativ.");
            line.RuleFor(l => l.DiscountPct).InclusiveBetween(0m, 100m).When(l => l.DiscountPct is not null).WithMessage("Reducerea este între 0 și 100%.");
            line.RuleFor(l => l.PriceReason).MaximumLength(500).WithMessage("Motivul prețului are cel mult 500 de caractere.");
            line.RuleForEach(l => l.Schedules).ChildRules(s =>
            {
                s.RuleFor(x => x.Qty).GreaterThan(0m).WithMessage("Cantitatea livrării trebuie să fie pozitivă.");
            });
        });
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class DecidePurchaseApprovalValidator : AbstractValidator<DecidePurchaseApproval>
{
    public DecidePurchaseApprovalValidator()
    {
        RuleFor(x => x.DocumentType).NotEmpty().WithMessage("Lipsește tipul documentului.");
        RuleFor(x => x.Decision).IsInEnum().WithMessage("Decizia nu este validă.");
        RuleFor(x => x.Comment).NotEmpty().When(x => x.Decision != ApprovalDecision.Approved).WithMessage("Returnarea și respingerea cer un comentariu.");
        RuleFor(x => x.Comment).MaximumLength(1000).WithMessage("Comentariul are cel mult 1000 de caractere.");
    }
}
