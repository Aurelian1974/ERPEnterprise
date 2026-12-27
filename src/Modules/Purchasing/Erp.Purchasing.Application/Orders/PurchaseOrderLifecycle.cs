using System.Globalization;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Suppliers;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Orders;

// Comanda dupa trimitere (02.04, A3.2): confirmarea furnizorului cu diferentele ei, reviziile, inchiderea restului, anularea si urmarirea zilnica.

/// <summary>Decizia pe o cantitate confirmata mai mica decat cea comandata (A3 4.4): restul se inchide sau ramane restanta pe o livrare noua.</summary>
public enum QuantityDecision : byte
{
    CloseRest = 1,
    KeepAsBacklog = 2,
}

/// <summary>Decizia pe o data mai tarzie sau pe un pret peste toleranta: se accepta sau se contesta (ramane neconfirmata).</summary>
public enum DifferenceDecision : byte
{
    Accept = 1,
    Contest = 2,
}

/// <summary>
/// Confirmarea unei livrari: cantitatea si data confirmate (goale = neschimbate). O cantitate mai mica cere QuantityDecision (BacklogDate = data furnizorului
/// pentru restanta, optionala); o data mai tarzie cere DateDecision.
/// </summary>
public sealed record ConfirmScheduleInput(long ScheduleId, decimal? ConfirmedQty, DateOnly? ConfirmedDate, QuantityDecision? QtyDecision, DateOnly? BacklogDate,
    DifferenceDecision? DateDecision);

public sealed record ConfirmLineInput(long LineId, decimal? ConfirmedUnitPrice, DifferenceDecision? PriceDecision, IReadOnlyList<ConfirmScheduleInput>? Schedules);

/// <summary>Ce are de facut handlerul dupa salvarea confirmarii, pe linie: restul de inchis (UM de baza) si pretul acceptat peste toleranta, de aplicat prin revizie.</summary>
public sealed record ConfirmLineAction(long LineId, decimal CloseRestBase, decimal? RevisePrice);

/// <summary>Comanda dupa o operatie de stare (confirmare): identificator, numar, stare, revizie, furnizor.</summary>
public sealed record OrderBrief(long Id, string Number, PurchaseOrderStatus Status, short Revision, int PartnerId, byte[] RowVersion);

public sealed record ConfirmResult(OrderBrief Order, IReadOnlyList<ConfirmLineAction> Actions, IReadOnlyList<OrderConfirmedLine> Lines);

public sealed record OrderConfirmed(long Id, PurchaseOrderStatus Status, short Revision, bool Revised);

public sealed record PurchaseOrderRevisionRow(long Id, short Revision, DateTime ChangedAt, int ChangedBy, string Reason, decimal NetAmountRonBefore, decimal NetAmountRonAfter,
    bool RequiredReapproval, DateTime? SentAt);

/// <summary>Rezultatul reviziei: numarul noii versiuni, daca a cerut reaprobare (si atunci nu s-a trimis) si valorile in lei de dinainte si de dupa.</summary>
public sealed record PurchaseOrderRevised(long Id, string Number, PurchaseOrderStatus Status, short Revision, int PartnerId, bool NeedsApproval, decimal NetAmountRonBefore,
    decimal NetAmountRonAfter, byte[] RowVersion);

public sealed record PurchaseOrderCancelled(long Id, string? Number, PurchaseOrderStatus Status, int PartnerId, bool WasSent, byte[] RowVersion);

/// <summary>O reamintire care trebuie sa plece (A3 4.5): Kind 1 comanda neconfirmata, 2 livrari intarziate.</summary>
public sealed record OrderReminder(long OrderId, string Number, byte Kind, int PartnerId, string PartnerName, string? SupplierEmail, bool AutoEmailSupplier, int BuyerUserId,
    DateOnly? ExpectedDate, DateTime? SentAt);

public sealed record OrderLateLine(long OrderId, short LineNumber, string VariantCode, string VariantName, string UomCode, decimal RestQty, DateOnly ExpectedDate);

public sealed record FollowUpResult(IReadOnlyList<OrderReminder> Reminders, IReadOnlyList<OrderLateLine> LateLines);

/// <summary>Rezultatul rularii jobului pe o firma: reamintirile inregistrate si cate au plecat pe email catre furnizor.</summary>
public sealed record FollowUpRun(int Reminders, int EmailsSent);

public sealed record StateRefresh(PurchaseOrderStatus OldStatus, PurchaseOrderStatus NewStatus);

// ---------- Comenzi ----------

/// <summary>
/// Inregistreaza confirmarea furnizorului (ecranul a3-04): diferentele (cantitate mai mica, data mai tarzie, pret peste toleranta) se decid explicit, altfel
/// salvarea e refuzata (53211). Restul de inchis se inchide in Nucleu, pretul acceptat peste toleranta trece printr-o revizie, iar starea devine „Confirmata”.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderManage)]
[Audited("Purch.PurchaseOrder.Confirm")]
public sealed record RecordOrderConfirmation(long OrderId, string? SupplierRef, byte Source, IReadOnlyList<ConfirmLineInput> Lines) : ICommand<OrderConfirmed>;

/// <summary>
/// Revizia unei comenzi trimise sau confirmate (A3 4.6): toate liniile existente (cu LineNumber) plus cele noi; o creste de valoare peste toleranta cere reaprobare
/// si nu se retrimite pana la aprobare. Furnizorul, moneda si gestiunea nu se schimba (53210).
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderManage)]
[Audited("Purch.PurchaseOrder.Revise")]
public sealed record RevisePurchaseOrder(long Id, string Reason, DateOnly? RequestedDate, short? PaymentTermDays, decimal? AdvancePct, string? Incoterm, string? IncotermPlace,
    string? TransportModeCode, string? SupplierEmail, string? NoteToSupplier, string? InternalNote, IReadOnlyList<OrderLineInput> Lines, byte[] RowVersion) : ICommand<PurchaseOrderRevised>;

/// <summary>
/// Inchide restul unei linii sau, fara LineId, al tuturor liniilor comenzii, cu motiv; restul dispare din „de primit”. Cand nu mai ramane nimic, comanda se inchide.
/// SupplierFault (A7 3.8): true = furnizorul n-a livrat (livrarea ramane in indicatori ca nelivrata, ca pana acum); false = la cererea noastra (livrarea iese).
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderManage)]
[Audited("Purch.PurchaseOrder.CloseLine")]
public sealed record ClosePurchaseOrderLine(long OrderId, long? LineId, string Reason, bool SupplierFault = true) : ICommand<StateRefresh>;

/// <summary>Redeschide o linie inchisa manual; o comanda inchisa revine in „Confirmata”.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderManage)]
[Audited("Purch.PurchaseOrder.ReopenLine")]
public sealed record ReopenPurchaseOrderLine(long OrderId, long LineId) : ICommand<StateRefresh>;

/// <summary>Anuleaza comanda, cu motiv; dupa trimitere doar fara documente in aval (53206), iar furnizorul primeste emailul de anulare.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderCancel)]
[Audited("Purch.PurchaseOrder.Cancel")]
public sealed record CancelPurchaseOrder(long Id, string Reason) : ICommand<PurchaseOrderCancelled>;

/// <summary>Jobul zilnic al unei firme (A3 4.5), rulat de PurchaseOrderFollowUpJob in contextul de sistem: reamintiri de confirmare si de intarziere.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderManage)]
public sealed record RunPurchaseOrderFollowUp(DateOnly Today) : ICommand<FollowUpRun>;

/// <summary>Reviziile comenzii, cele mai noi primele (a3-05); cu Revision, si instantaneul versiunii inlocuite (JSON), pentru comparatie.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderView)]
public sealed record GetPurchaseOrderRevisions(long OrderId) : IQuery<IReadOnlyList<PurchaseOrderRevisionRow>>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderView)]
public sealed record GetPurchaseOrderRevisionSnapshot(long OrderId, short Revision) : IQuery<string>;

internal sealed class RecordOrderConfirmationValidator : AbstractValidator<RecordOrderConfirmation>
{
    public RecordOrderConfirmationValidator()
    {
        RuleFor(x => x.OrderId).GreaterThan(0);
        RuleFor(x => x.SupplierRef).MaximumLength(100).WithMessage("Referința furnizorului are cel mult 100 de caractere.");
        RuleFor(x => x.Source).InclusiveBetween((byte)1, (byte)3).WithMessage("Sursa confirmării nu este validă.");
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Confirmarea trebuie să aibă cel puțin o linie.");
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.ConfirmedUnitPrice).GreaterThanOrEqualTo(0m).When(l => l.ConfirmedUnitPrice is not null).WithMessage("Prețul confirmat nu poate fi negativ.");
            line.RuleForEach(l => l.Schedules).ChildRules(s =>
            {
                s.RuleFor(x => x.ConfirmedQty).GreaterThanOrEqualTo(0m).When(x => x.ConfirmedQty is not null).WithMessage("Cantitatea confirmată nu poate fi negativă.");
            });
        });
    }
}

internal sealed class RevisePurchaseOrderValidator : AbstractValidator<RevisePurchaseOrder>
{
    public RevisePurchaseOrderValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500).WithMessage("Motivul reviziei este obligatoriu (cel mult 500 de caractere).");
        RuleFor(x => x.SupplierEmail).OptionalEmail();
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Revizia trebuie să conțină liniile comenzii.");
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.ItemVariantId).GreaterThan(0).WithMessage("Alegeți varianta articolului.");
            line.RuleFor(l => l.Qty).GreaterThan(0m).WithMessage("Cantitatea trebuie să fie pozitivă.");
        });
        RuleFor(x => x.RowVersion).NotEmpty().WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class ClosePurchaseOrderLineValidator : AbstractValidator<ClosePurchaseOrderLine>
{
    public ClosePurchaseOrderLineValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(500).WithMessage("Motivul închiderii este obligatoriu.");
}

internal sealed class CancelPurchaseOrderValidator : AbstractValidator<CancelPurchaseOrder>
{
    public CancelPurchaseOrderValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(500).WithMessage("Motivul anulării este obligatoriu.");
}

// ---------- Serviciul de revizie ----------

/// <summary>Revizia unei comenzi, comuna comenzii „Revizuieste” si pretului acceptat din confirmare (A3 4.4 si 4.6).</summary>
public sealed class PurchaseOrderReviser(IPurchaseOrderStore store, PurchaseOrderBuilder builder, IPurchaseOrderSender sender, PurchaseOrderExceptions exceptions,
    Suppliers.SupplierBlockGuard blocks, ICurrentContext context)
{
    public async Task<PurchaseOrderRevised> ReviseAsync(RevisePurchaseOrder request, CancellationToken ct)
    {
        var detail = await store.GetAsync(context.CompanyId, request.Id, ct).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        var h = detail.Header;
        var next = detail.Lines.Count == 0 ? 0 : detail.Lines.Max(l => l.LineNumber);
        var lines = request.Lines.Select(l => l.LineNumber is null ? l with { LineNumber = ++next } : l).ToList();
        var save = new SavePurchaseOrder(h.Id, h.PartnerId, h.DocDate, h.CurrencyCode, h.DeliveryWarehouseId, request.RequestedDate ?? h.RequestedDate, h.BuyerUserId,
            request.PaymentTermDays ?? h.PaymentTermDays, request.AdvancePct ?? h.AdvancePct, request.Incoterm ?? h.Incoterm, request.IncotermPlace ?? h.IncotermPlace,
            request.TransportModeCode ?? h.TransportModeCode, request.SupplierEmail ?? h.SupplierEmail, h.Language, request.NoteToSupplier ?? h.NoteToSupplier,
            request.InternalNote ?? h.InternalNote, null, lines, request.RowVersion);
        var build = await builder.BuildAsync(save, keepLineNumbers: true, ct).ConfigureAwait(false);
        if (build.Order.NetAmountRon > h.NetAmountRon)
        {
            await blocks.EnsureNotBlockedAsync(h.PartnerId, ct).ConfigureAwait(false);
        }

        var revised = await store.ReviseAsync(context.CompanyId, request.Id, request.Reason, build.Order, context.UserId, ct).ConfigureAwait(false);
        if (!revised.NeedsApproval)
        {
            await exceptions.RecordRevisionAfterConfirmationAsync(request.Id, ct).ConfigureAwait(false);
            await sender.SendRevisionAsync(request.Id, ct).ConfigureAwait(false);
        }

        return revised;
    }
}

// ---------- Handlere ----------

internal sealed class RecordOrderConfirmationHandler(IPurchaseOrderStore store, IDocumentLinkService links, PurchaseOrderReviser reviser, ICurrentContext context,
    IOutbox outbox, IAuditScope audit) : ICommandHandler<RecordOrderConfirmation, OrderConfirmed>
{
    public async Task<OrderConfirmed> Handle(RecordOrderConfirmation request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var result = await store.ConfirmAsync(companyId, request, context.UserId, cancellationToken).ConfigureAwait(false);

        // Restul inchis dupa confirmare iese din „de primit” (Nucleu: DocumentLineClosure); pretul acceptat peste toleranta trece printr-o revizie (4.4).
        foreach (var action in result.Actions.Where(a => a.CloseRestBase > 0))
        {
            await links.CloseLineAsync(new SourceLineKey(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.PurchaseOrder, request.OrderId, action.LineId,
                PurchaseConsumptionGroups.Receive), action.CloseRestBase, "Furnizorul livrează cantitate mai mică", cancellationToken).ConfigureAwait(false);
        }

        var revised = false;
        var priced = result.Actions.Where(a => a.RevisePrice is not null).ToList();
        if (priced.Count > 0)
        {
            var detail = await store.GetAsync(companyId, request.OrderId, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
            var lines = detail.Lines.Select(l => new OrderLineInput(l.ItemVariantId, l.UomId, l.Qty, priced.FirstOrDefault(a => a.LineId == l.Id)?.RevisePrice ?? l.UnitPrice,
                l.DiscountPct, priced.Any(a => a.LineId == l.Id) ? "Preț confirmat de furnizor" : l.PriceReason, l.VatRateId, l.CostCenterId, l.ProjectId,
                [.. l.Schedules.Select(s => new OrderScheduleInput(s.Seq, s.RequestedDate, s.Qty))], l.LineNumber)).ToList();
            await reviser.ReviseAsync(new RevisePurchaseOrder(request.OrderId, "Preț acceptat din confirmarea furnizorului", null, null, null, null, null, null, null, null, null,
                lines, detail.Header.RowVersion), cancellationToken).ConfigureAwait(false);
            revised = true;
        }

        await store.RefreshStateAsync(companyId, request.OrderId, context.UserId, cancellationToken).ConfigureAwait(false);
        await outbox.EnqueueAsync(new ComandaFurnizorConfirmata(request.OrderId, result.Order.Number, result.Order.PartnerId, result.Lines)
            { CompanyId = companyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.PurchaseOrder", request.OrderId, new { Confirmation = true, request.SupplierRef, Differences = result.Lines.Count(l => l.HasDifference), revised });
        var now = await store.GetAsync(companyId, request.OrderId, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        return new OrderConfirmed(request.OrderId, now.Header.Status, now.Header.Revision, revised);
    }
}

internal sealed class RevisePurchaseOrderHandler(PurchaseOrderReviser reviser, IAuditScope audit) : ICommandHandler<RevisePurchaseOrder, PurchaseOrderRevised>
{
    public async Task<PurchaseOrderRevised> Handle(RevisePurchaseOrder request, CancellationToken cancellationToken)
    {
        var revised = await reviser.ReviseAsync(request, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.PurchaseOrder", request.Id, new { request.Reason, revised.Revision, revised.NeedsApproval, revised.NetAmountRonBefore, revised.NetAmountRonAfter });
        return revised;
    }
}

internal sealed class ClosePurchaseOrderLineHandler(IPurchaseOrderStore store, IDocumentLinkService links, ICurrentContext context, IOutbox outbox, IAuditScope audit)
    : ICommandHandler<ClosePurchaseOrderLine, StateRefresh>
{
    public async Task<StateRefresh> Handle(ClosePurchaseOrderLine request, CancellationToken cancellationToken)
    {
        var detail = await store.GetAsync(context.CompanyId, request.OrderId, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        if (detail.Header.Status is not (PurchaseOrderStatus.Sent or PurchaseOrderStatus.Confirmed))
        {
            throw new ErpException(ErpErrorKind.Conflict, "PURCH_ORDER_NOT_EDITABLE", "Se închide restul doar la o comandă trimisă sau confirmată.");
        }

        var targets = detail.Lines.Where(l => request.LineId is null ? !l.IsClosed : l.Id == request.LineId).ToList();
        if (targets.Count == 0)
        {
            throw new ErpException(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Linia nu există sau este deja închisă.");
        }

        var closed = new List<OrderClosedLine>();
        foreach (var line in targets)
        {
            var key = new SourceLineKey(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.PurchaseOrder, request.OrderId, line.Id, PurchaseConsumptionGroups.Receive);
            var available = (await links.GetAvailableAsync([key], cancellationToken).ConfigureAwait(false)).Single().Available;
            if (available > 0)
            {
                await links.CloseLineAsync(key, available, request.Reason.Trim(), cancellationToken).ConfigureAwait(false);
                await store.SetClosedRestFaultAsync(context.CompanyId, line.Id, request.SupplierFault ? (byte)1 : (byte)2, cancellationToken).ConfigureAwait(false);
                closed.Add(new OrderClosedLine(line.ItemVariantId, available));
            }
        }

        var refresh = await store.RefreshStateAsync(context.CompanyId, request.OrderId, context.UserId, cancellationToken).ConfigureAwait(false);
        if (refresh.NewStatus == PurchaseOrderStatus.Closed && refresh.OldStatus != PurchaseOrderStatus.Closed)
        {
            await outbox.EnqueueAsync(new ComandaFurnizorInchisa(request.OrderId, detail.Header.Number ?? string.Empty, (byte)(closed.Count == 0 ? 1 : 2), closed)
                { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Purch.PurchaseOrder", request.OrderId, new { ClosedRest = true, request.LineId, request.Reason, Status = refresh.NewStatus.ToString() });
        return refresh;
    }
}

internal sealed class ReopenPurchaseOrderLineHandler(IPurchaseOrderStore store, IDocumentLinkService links, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<ReopenPurchaseOrderLine, StateRefresh>
{
    public async Task<StateRefresh> Handle(ReopenPurchaseOrderLine request, CancellationToken cancellationToken)
    {
        var detail = await store.GetAsync(context.CompanyId, request.OrderId, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        if (detail.Lines.All(l => l.Id != request.LineId))
        {
            throw new ErpException(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Linia nu există în comandă.");
        }

        await links.ReopenLineAsync(new SourceLineKey(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.PurchaseOrder, request.OrderId, request.LineId,
            PurchaseConsumptionGroups.Receive), cancellationToken).ConfigureAwait(false);
        await store.SetClosedRestFaultAsync(context.CompanyId, request.LineId, null, cancellationToken).ConfigureAwait(false);
        var refresh = await store.RefreshStateAsync(context.CompanyId, request.OrderId, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.PurchaseOrder", request.OrderId, new { ReopenedLine = request.LineId, Status = refresh.NewStatus.ToString() });
        return refresh;
    }
}

internal sealed class CancelPurchaseOrderHandler(IPurchaseOrderStore store, IPurchaseOrderSender sender, ICurrentContext context, IOutbox outbox, IAuditScope audit)
    : ICommandHandler<CancelPurchaseOrder, PurchaseOrderCancelled>
{
    public async Task<PurchaseOrderCancelled> Handle(CancelPurchaseOrder request, CancellationToken cancellationToken)
    {
        var detail = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        var result = await store.CancelAsync(context.CompanyId, request.Id, request.Reason.Trim(), context.UserId, cancellationToken).ConfigureAwait(false);
        if (result.WasSent)
        {
            await sender.SendCancellationAsync(request.Id, request.Reason.Trim(), cancellationToken).ConfigureAwait(false);
            // Cantitatea ramasa de primit la anulare (UM de baza): ce nu mai vine de la furnizor.
            var open = detail.Lines.Select(l => new OrderClosedLine(l.ItemVariantId, Math.Max(0m, l.QtyBase - (l.ReceivedQty + l.ClosedQty) * (l.Qty == 0 ? 0 : l.QtyBase / l.Qty))))
                .Where(l => l.ClosedQtyBase > 0).ToList();
            await outbox.EnqueueAsync(new ComandaFurnizorInchisa(request.Id, result.Number ?? string.Empty, 3, open)
                { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Purch.PurchaseOrder", request.Id, new { Cancelled = true, request.Reason, result.WasSent });
        return result;
    }
}

internal sealed class RunPurchaseOrderFollowUpHandler(IPurchaseOrderStore store, IEmailOutbox email, ICompanyDirectory companies, ICurrentContext context)
    : ICommandHandler<RunPurchaseOrderFollowUp, FollowUpRun>
{
    private static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");

    public async Task<FollowUpRun> Handle(RunPurchaseOrderFollowUp request, CancellationToken cancellationToken)
    {
        var due = await store.FollowUpAsync(context.CompanyId, request.Today, cancellationToken).ConfigureAwait(false);
        if (due.Reminders.Count == 0)
        {
            return new FollowUpRun(0, 0);
        }

        var company = await companies.GetAtAsync(context.CompanyId, request.Today, cancellationToken).ConfigureAwait(false);
        var sent = 0;
        foreach (var r in due.Reminders.Where(r => r.AutoEmailSupplier && !string.IsNullOrWhiteSpace(r.SupplierEmail)))
        {
            string subject, body;
            if (r.Kind == 1)
            {
                subject = $"Reamintire: confirmarea comenzii {r.Number} · {company.Name}";
                body = $"""
                    Stimați parteneri,

                    Comanda {r.Number}, trimisă la {r.SentAt?.ToString("dd.MM.yyyy", Romanian)}, nu a fost încă confirmată. Vă rugăm să ne confirmați cantitățile, prețurile și datele de livrare.

                    Cu stimă,
                    {company.Name}
                    """;
            }
            else
            {
                var lines = string.Join(Environment.NewLine, due.LateLines.Where(l => l.OrderId == r.OrderId)
                    .Select(l => $"- {l.VariantCode} {l.VariantName}: {l.RestQty.ToString("0.######", Romanian)} {l.UomCode}, așteptat la {l.ExpectedDate.ToString("dd.MM.yyyy", Romanian)}"));
                subject = $"Livrare întârziată: comanda {r.Number} · {company.Name}";
                body = $"""
                    Stimați parteneri,

                    Pentru comanda {r.Number} au depășit data de livrare următoarele linii:
                    {lines}

                    Vă rugăm să ne comunicați data la care veți livra.

                    Cu stimă,
                    {company.Name}
                    """;
            }

            await email.EnqueueAsync(new EmailRequest(r.SupplierEmail!.Trim(), null, subject, body, false, [], PurchaseDocumentTypes.PurchaseOrder, r.OrderId), cancellationToken)
                .ConfigureAwait(false);
            sent++;
        }

        return new FollowUpRun(due.Reminders.Count, sent);
    }
}

internal sealed class GetPurchaseOrderRevisionsHandler(IPurchaseOrderStore store, ICurrentContext context) : IQueryHandler<GetPurchaseOrderRevisions, IReadOnlyList<PurchaseOrderRevisionRow>>
{
    public Task<IReadOnlyList<PurchaseOrderRevisionRow>> Handle(GetPurchaseOrderRevisions request, CancellationToken cancellationToken) =>
        store.ListRevisionsAsync(context.CompanyId, request.OrderId, cancellationToken);
}

internal sealed class GetPurchaseOrderRevisionSnapshotHandler(IPurchaseOrderStore store, ICurrentContext context) : IQueryHandler<GetPurchaseOrderRevisionSnapshot, string>
{
    public async Task<string> Handle(GetPurchaseOrderRevisionSnapshot request, CancellationToken cancellationToken) =>
        await store.GetRevisionSnapshotAsync(context.CompanyId, request.OrderId, request.Revision, cancellationToken).ConfigureAwait(false)
        ?? throw new ErpException(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Revizia nu există.");
}
