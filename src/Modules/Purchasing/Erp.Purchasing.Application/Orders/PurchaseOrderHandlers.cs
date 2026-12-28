using System.Globalization;
using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application.Import;
using Erp.Purchasing.Application.Settings;
using Erp.Purchasing.Application.Suppliers;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Orders;

/// <summary>Reguli pure ale comenzii, fara acces la date (testate separat).</summary>
public static class PurchaseOrderRules
{
    /// <summary>
    /// Repartizeaza cantitatea primita pe linie (in UM a liniei) pe livrari, in ordinea datelor cerute si a numerelor de ordine (A3 2, regula 2): o primire
    /// acopera intai livrarile cele mai apropiate, doar pentru urmarire; NIR-ul consuma linia, nu livrarea.
    /// </summary>
    public static IReadOnlyList<PurchaseOrderScheduleDto> AllocateReceived(IReadOnlyList<PurchaseOrderScheduleDto> schedules, decimal receivedQty)
    {
        var left = Math.Max(0m, receivedQty);
        var allocated = new Dictionary<long, decimal>();
        foreach (var s in schedules.OrderBy(x => x.RequestedDate).ThenBy(x => x.Seq))
        {
            var take = Math.Min(left, s.Qty);
            allocated[s.Id] = take;
            left -= take;
        }

        return [.. schedules.Select(s => s with { ReceivedQty = allocated[s.Id] })];
    }

    /// <summary>Alege sursa pretului si reducerea unei linii fata de propunere: pretul egal cu cel propus pastreaza sursa propunerii, altfel e manual (A3 3.3).</summary>
    public static (decimal UnitPrice, decimal Discount, OrderPriceSource Source, decimal? Proposed) ChoosePrice(decimal? enteredPrice, decimal? enteredDiscount, ProposedPrice? proposed)
    {
        if (enteredPrice is null)
        {
            return proposed is null
                ? (0m, enteredDiscount ?? 0m, OrderPriceSource.Manual, null)
                : (proposed.UnitPrice, enteredDiscount ?? proposed.DiscountPct, (OrderPriceSource)proposed.Source, proposed.UnitPrice);
        }

        return proposed is not null && PrecisionRounding.Stored(enteredPrice.Value) == PrecisionRounding.Stored(proposed.UnitPrice)
            ? (enteredPrice.Value, enteredDiscount ?? proposed.DiscountPct, (OrderPriceSource)proposed.Source, proposed.UnitPrice)
            : (enteredPrice.Value, enteredDiscount ?? 0m, OrderPriceSource.Manual, proposed?.UnitPrice);
    }

    /// <summary>Valoarea fara TVA a unei linii: cantitate × pret × (1 − reducere), rotunjita la bani; aceeasi la salvare si in estimarea din formular.</summary>
    public static decimal LineNet(IPrecisionService precision, PrecisionInfo info, decimal qty, decimal unitPrice, decimal discountPct) =>
        precision.RoundAmount(qty * unitPrice * (1m - (discountPct / 100m)), info);

    /// <summary>
    /// Pretul confirmat cere decizie numai peste ambele tolerante ale firmei (procent si valoare pe linie), ca in purch.usp_PurchaseOrder_Confirm (53211), unde un
    /// pret comandat zero nu cere decizie.
    /// </summary>
    public static bool PriceNeedsDecision(decimal ordered, decimal confirmed, decimal qty, decimal tolerancePct, decimal toleranceAmount)
    {
        var delta = Math.Abs(confirmed - ordered);
        return delta != 0m && ordered != 0m && delta * 100m > tolerancePct * ordered && delta * qty > toleranceAmount;
    }

    /// <summary>Adresa la care pleaca comanda: cea de pe comanda, apoi adresa de comenzi din conditiile furnizorului, apoi emailul din fisa partenerului; null daca niciuna.</summary>
    public static string? Recipient(string? orderEmail, string? termsEmail, string? partnerEmail) =>
        new[] { orderEmail, termsEmail, partnerEmail }.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim();

    /// <summary>Comanda cu aprobare automata pleaca singura (OrderSendMode = 2) doar daca are adresa de email; fara adresa o marcheaza trimisa un om, dupa ce a transmis-o pe alt canal.</summary>
    public static bool ShouldAutoSend(byte sendMode, string? recipient) => sendMode == 2 && !string.IsNullOrWhiteSpace(recipient);
}

internal sealed class SearchPurchaseOrdersHandler(IPurchaseOrderStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<SearchPurchaseOrders, CostSourcePage<PurchaseOrderRow>>
{
    public Task<CostSourcePage<PurchaseOrderRow>> Handle(SearchPurchaseOrders request, CancellationToken cancellationToken) =>
        store.RegisterAsync(context.CompanyId, request.View, request.PartnerId, request.BuyerUserId, CostSources.Of(request), OrderDays.Today(time), cancellationToken);
}

internal sealed class GetPurchaseOrderCountersHandler(IPurchaseOrderStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetPurchaseOrderCounters, IReadOnlyList<ListCounter>>
{
    public Task<IReadOnlyList<ListCounter>> Handle(GetPurchaseOrderCounters request, CancellationToken cancellationToken) =>
        store.CountersAsync(context.CompanyId, OrderDays.Today(time), cancellationToken);
}

internal sealed class ListOpenPurchaseOrdersHandler(IPurchaseOrderStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<ListOpenPurchaseOrders, IReadOnlyList<PurchaseOrderRow>>
{
    public Task<IReadOnlyList<PurchaseOrderRow>> Handle(ListOpenPurchaseOrders request, CancellationToken cancellationToken) =>
        store.ListOpenAsync(context.CompanyId, request.From, request.To, OrderDays.Today(time), cancellationToken);
}

internal sealed class GetPurchaseOrderHandler(IPurchaseOrderStore store, ICurrentContext context) : IQueryHandler<GetPurchaseOrder, PurchaseOrderDetail>
{
    public async Task<PurchaseOrderDetail> Handle(GetPurchaseOrder request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
}

internal sealed class PreviewOrderAmountsHandler(IPrecisionService precision, ICurrentContext context) : IQueryHandler<PreviewOrderAmounts, OrderAmounts>
{
    public async Task<OrderAmounts> Handle(PreviewOrderAmounts request, CancellationToken cancellationToken)
    {
        var info = await precision.ResolveAsync(context.CompanyId, null, null, cancellationToken).ConfigureAwait(false);
        var lines = request.Lines.Select(l => PurchaseOrderRules.LineNet(precision, info, l.Qty, l.UnitPrice, l.DiscountPct)).ToList();
        return new OrderAmounts([.. lines.Select(n => new OrderLineAmount(n))], lines.Sum());
    }
}

internal sealed class PreviewOrderConfirmationHandler(IPurchaseOrderStore store, IPurchaseSettingsStore settings, ICurrentContext context)
    : IQueryHandler<PreviewOrderConfirmation, IReadOnlyList<ConfirmedPriceCheck>>
{
    public async Task<IReadOnlyList<ConfirmedPriceCheck>> Handle(PreviewOrderConfirmation request, CancellationToken cancellationToken)
    {
        var order = await store.GetAsync(context.CompanyId, request.OrderId, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        var config = await settings.GetAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var lines = order.Lines.ToDictionary(l => l.Id);
        return [.. request.Lines.Where(l => lines.ContainsKey(l.LineId)).Select(l => new ConfirmedPriceCheck(l.LineId, l.ConfirmedUnitPrice,
            PurchaseOrderRules.PriceNeedsDecision(lines[l.LineId].UnitPrice, l.ConfirmedUnitPrice, lines[l.LineId].Qty, config.PriceVarianceTolerancePct,
                config.PriceVarianceToleranceAmount)))];
    }
}

internal sealed class GetPurchaseOrderPdfHandler(IPurchaseOrderStore store, IPurchaseOrderPrinter printer, ICompanyDirectory companies, IWarehouseLookup warehouses,
    ICurrentContext context) : IQueryHandler<GetPurchaseOrderPdf, PurchaseOrderPdf>
{
    public async Task<PurchaseOrderPdf> Handle(GetPurchaseOrderPdf request, CancellationToken cancellationToken)
    {
        var detail = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        var h = detail.Header;
        var company = await companies.GetAtAsync(context.CompanyId, h.DocDate, cancellationToken).ConfigureAwait(false);
        var warehouse = h.DeliveryWarehouseId is int warehouseId ? await warehouses.GetAsync(warehouseId, cancellationToken).ConfigureAwait(false) : null;
        var name = h.Number is null ? $"Comanda ciorna {h.Id.ToString(CultureInfo.InvariantCulture)}" : $"Comanda {h.Number.Replace('/', '-')}";
        return new PurchaseOrderPdf($"{name}.pdf", printer.Print(detail, company, warehouse?.Name));
    }
}

internal sealed class ProposeOrderPricesHandler(ISupplierPriceProvider provider, ICurrentContext context) : IQueryHandler<ProposeOrderPrices, IReadOnlyList<ProposedPrice?>>
{
    public async Task<IReadOnlyList<ProposedPrice?>> Handle(ProposeOrderPrices request, CancellationToken cancellationToken)
    {
        if (request.Lines.Count == 0)
        {
            return [];
        }

        var proposed = await provider.ProposeAsync(context.CompanyId, request.PartnerId, request.Date, request.CurrencyCode.ToUpperInvariant(),
            [.. request.Lines.Select(l => (l.ItemVariantId, l.UomId, l.Qty))], cancellationToken).ConfigureAwait(false);
        return [.. request.Lines.Select((_, i) => proposed.TryGetValue(i, out var p) ? p : null)];
    }
}

internal sealed class GetPendingApprovalsHandler(IPurchaseOrderStore store, ICurrentContext context) : IQueryHandler<GetPendingApprovals, IReadOnlyList<PendingApprovalDto>>
{
    public Task<IReadOnlyList<PendingApprovalDto>> Handle(GetPendingApprovals request, CancellationToken cancellationToken) =>
        store.ListPendingAsync(context.CompanyId, context.UserId, cancellationToken);
}

internal sealed class GetApprovalPlanHandler(IPurchaseOrderStore store, ICurrentContext context) : IQueryHandler<GetApprovalPlan, ApprovalPlan>
{
    public Task<ApprovalPlan> Handle(GetApprovalPlan request, CancellationToken cancellationToken) =>
        store.PlanAsync(context.CompanyId, ApprovalDocumentTypes.PurchaseOrder, request.OrderId, cancellationToken);
}

internal sealed class GetApprovalRulesHandler(IPurchaseOrderStore store, ICurrentContext context) : IQueryHandler<GetApprovalRules, IReadOnlyList<PurchaseApprovalRuleDto>>
{
    public Task<IReadOnlyList<PurchaseApprovalRuleDto>> Handle(GetApprovalRules request, CancellationToken cancellationToken) =>
        store.ListRulesAsync(context.CompanyId, request.DocumentType, cancellationToken);
}

internal sealed class GetPurchaseApproverOptionsHandler(IPurchaseOrderStore store, ICurrentContext context) : IQueryHandler<GetPurchaseApproverOptions, PurchaseApproverOptionsDto>
{
    public Task<PurchaseApproverOptionsDto> Handle(GetPurchaseApproverOptions request, CancellationToken cancellationToken) =>
        store.ApproverOptionsAsync(context.CompanyId, cancellationToken);
}

internal sealed class SavePurchaseApprovalRulesHandler(IPurchaseOrderStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SavePurchaseApprovalRules, int>
{
    public async Task<int> Handle(SavePurchaseApprovalRules request, CancellationToken cancellationToken)
    {
        var count = await store.SaveRulesAsync(context.CompanyId, request.DocumentType, request.Rules, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.PurchaseApprovalRule", null, new { request.DocumentType, Rules = count });
        return count;
    }
}

internal sealed class SubmitPurchaseOrderHandler(IPurchaseOrderStore store, INumberSeriesService numbers, IPurchaseOrderSender sender, ApprovalNotifier approvals,
    PurchaseOrderExceptions exceptions, Suppliers.SupplierBlockGuard blocks, ICurrentContext context, IAuditScope audit) : ICommandHandler<SubmitPurchaseOrder, PurchaseOrderSubmitted>
{
    public async Task<PurchaseOrderSubmitted> Handle(SubmitPurchaseOrder request, CancellationToken cancellationToken)
    {
        var detail = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        if (detail.Header.Status == PurchaseOrderStatus.Draft)
        {
            await blocks.EnsureNotBlockedAsync(detail.Header.PartnerId, cancellationToken).ConfigureAwait(false);
        }

        string? number = null;
        if (detail.Header.Number is null && detail.Header.Status == PurchaseOrderStatus.Draft)
        {
            // Numarul se aloca in tranzactia comenzii (fara goluri: un rollback il anuleaza); starile gresite sunt refuzate de procedura (53201).
            number = (await numbers.NextAsync(context.CompanyId, PurchaseDocumentTypes.PurchaseOrder, detail.Header.DocDate, cancellationToken,
                choice: new NumberSeriesChoice(UserId: context.UserId)).ConfigureAwait(false)).Formatted;
        }

        var result = await store.SubmitAsync(context.CompanyId, request.Id, number, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.PurchaseOrder", request.Id, new { result.Number, Status = result.Status.ToString(), result.RequiredLevel });
        if (result.Status == PurchaseOrderStatus.Approved)
        {
            // Fara aprobare ceruta, cel care trimite aproba si abaterile de pret (A7 3.5).
            await exceptions.RecordPriceOverridesAsync(result.Id, cancellationToken).ConfigureAwait(false);
            await sender.SendIfAutomaticAsync(result.Id, cancellationToken).ConfigureAwait(false);
        }
        else if (result.Status == PurchaseOrderStatus.PendingApproval)
        {
            await approvals.NotifyAsync("PurchaseOrder", result.Id, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }
}

internal sealed class WithdrawPurchaseOrderHandler(IPurchaseOrderStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<WithdrawPurchaseOrder, PurchaseOrderWithdrawn>
{
    public async Task<PurchaseOrderWithdrawn> Handle(WithdrawPurchaseOrder request, CancellationToken cancellationToken)
    {
        var result = await store.WithdrawAsync(context.CompanyId, request.Id, request.Reason, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.PurchaseOrder", request.Id, new { Withdrawn = true });
        return result;
    }
}

internal sealed class DeletePurchaseOrderHandler(IPurchaseOrderStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<DeletePurchaseOrder, bool>
{
    public async Task<bool> Handle(DeletePurchaseOrder request, CancellationToken cancellationToken)
    {
        await store.DeleteAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.PurchaseOrder", request.Id, new { Deleted = true });
        return true;
    }
}

internal sealed class DecidePurchaseApprovalHandler(IPurchaseOrderStore store, IPurchaseOrderSender sender, ApprovalNotifier approvals, PurchaseOrderExceptions exceptions,
    Suppliers.SupplierBlockGuard blocks, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<DecidePurchaseApproval, ApprovalDecided>
{
    public async Task<ApprovalDecided> Handle(DecidePurchaseApproval request, CancellationToken cancellationToken)
    {
        var result = await store.DecideAsync(context.CompanyId, request.DocumentType, request.DocumentId, context.UserId, request.Decision, request.Comment, cancellationToken)
            .ConfigureAwait(false);
        if (request.Decision == ApprovalDecision.Approved)
        {
            // Comanda si revizia unui furnizor blocat intre timp nu se aproba (R154); refuzul anuleaza decizia. Blocarea din firma o verifica procedura.
            await blocks.EnsureNotBlockedAsync(result.PartnerId, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Purch.PurchaseOrder", request.DocumentId, new { Decision = request.Decision.ToString(), Status = result.Status.ToString(), result.CurrentLevel });
        if (result.Status == PurchaseOrderStatus.Approved && !result.RevisionApproved)
        {
            await exceptions.RecordPriceOverridesAsync(result.DocumentId, cancellationToken).ConfigureAwait(false);
            await sender.SendIfAutomaticAsync(result.DocumentId, cancellationToken).ConfigureAwait(false);
        }
        else if (result.RevisionApproved)
        {
            // Revizia aprobata dupa reaprobare pleaca acum la furnizor (A3 4.6); dupa confirmarea furnizorului e o exceptie aprobata (A7 3.5).
            await exceptions.RecordRevisionAfterConfirmationAsync(result.DocumentId, cancellationToken).ConfigureAwait(false);
            await sender.SendRevisionAsync(result.DocumentId, cancellationToken).ConfigureAwait(false);
            await store.MarkRevisionSentAsync(context.CompanyId, result.DocumentId, cancellationToken).ConfigureAwait(false);
        }
        else if (result.Status == PurchaseOrderStatus.PendingApproval && request.Decision == ApprovalDecision.Approved)
        {
            // Nivelul urmator (sau acelasi, cu aprobari lipsa) asteapta decizia: anunta aprobatorii lui si inlocuitorii lor.
            await approvals.NotifyAsync(request.DocumentType, result.DocumentId, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }
}

internal sealed class SendPurchaseOrderHandler(IPurchaseOrderSender sender, IAuditScope audit) : ICommandHandler<SendPurchaseOrder, PurchaseOrderSent>
{
    public async Task<PurchaseOrderSent> Handle(SendPurchaseOrder request, CancellationToken cancellationToken)
    {
        var sent = await sender.SendAsync(request.Id, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.PurchaseOrder", request.Id, new { Sent = true, Status = sent.Status.ToString() });
        return sent;
    }
}

/// <inheritdoc cref="IPurchaseOrderSender"/>
public sealed class PurchaseOrderSender(IPurchaseOrderStore store, ISupplierTermsStore supplierTerms, IPurchaseOrderPrinter printer, IAttachmentStore attachments,
    IEmailOutbox email, IOutbox outbox, ICompanyDirectory companies, IWarehouseLookup warehouses, Suppliers.SupplierBlockGuard blocks,
    ICurrentContext context) : IPurchaseOrderSender
{
    private static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");

    public async Task<PurchaseOrderSent> SendAsync(long orderId, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var sent = await store.SendAsync(companyId, orderId, context.UserId, ct).ConfigureAwait(false);
        var detail = await store.GetAsync(companyId, orderId, ct).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        var h = detail.Header;
        await blocks.EnsureNotBlockedAsync(h.PartnerId, ct).ConfigureAwait(false);
        var supplier = await supplierTerms.GetAsync(companyId, h.PartnerId, ct).ConfigureAwait(false);
        // Cu adresa de email (pe comanda sau in conditiile furnizorului) comanda pleaca pe email; fara ea se marcheaza doar trimisa (transmisa pe alt canal).
        var recipient = PurchaseOrderRules.Recipient(h.SupplierEmail, supplier.OrderEmail, supplier.PartnerEmail);
        var byEmail = !string.IsNullOrWhiteSpace(recipient);

        var company = await companies.GetAtAsync(companyId, h.DocDate, ct).ConfigureAwait(false);
        var warehouse = h.DeliveryWarehouseId is int warehouseId ? await warehouses.GetAsync(warehouseId, ct).ConfigureAwait(false) : null;
        var number = h.Number ?? sent.Number;
        using (var pdf = new MemoryStream(printer.Print(detail, company, warehouse?.Name), writable: false))
        {
            var attachmentId = await attachments.SaveAsync(PurchaseDocumentTypes.PurchaseOrder, orderId, $"Comanda {number.Replace('/', '-')}.pdf", "application/pdf", pdf, ct)
                .ConfigureAwait(false);
            if (byEmail)
            {
                var body = $"""
                    Stimați parteneri,

                    Vă transmitem atașat comanda {number} din {h.DocDate.ToString("dd.MM.yyyy", Romanian)}. Vă rugăm să ne confirmați cantitățile, prețurile și termenele de livrare, răspunzând la acest mesaj.

                    Cu stimă,
                    {h.BuyerName}
                    {company.Name}
                    """;
                await email.EnqueueAsync(new EmailRequest(recipient!.Trim(), null, $"Comanda {number} · {company.Name}", body, false, [attachmentId], PurchaseDocumentTypes.PurchaseOrder,
                    orderId), ct).ConfigureAwait(false);
            }
        }

        if (h.Revision == 0)
        {
            await outbox.EnqueueAsync(new ComandaFurnizorEmisa(orderId, number, h.PartnerId, h.CurrencyCode, h.NetAmount, h.NetAmountRon, h.DeliveryWarehouseId,
                [.. detail.Lines.Select(l => new OrderEventLine(l.ItemVariantId, l.QtyBase, [.. l.Schedules.Select(s => new OrderEventSchedule(s.RequestedDate, s.Qty))]))])
                { CompanyId = companyId, CorrelationId = context.CorrelationId }, ct).ConfigureAwait(false);
        }

        return sent;
    }

    public async Task SendRevisionAsync(long orderId, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var detail = await store.GetAsync(companyId, orderId, ct).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        var h = detail.Header;
        var supplier = await supplierTerms.GetAsync(companyId, h.PartnerId, ct).ConfigureAwait(false);
        var recipient = PurchaseOrderRules.Recipient(h.SupplierEmail, supplier.OrderEmail, supplier.PartnerEmail);
        var byEmail = !string.IsNullOrWhiteSpace(recipient);

        var company = await companies.GetAtAsync(companyId, h.DocDate, ct).ConfigureAwait(false);
        var warehouse = h.DeliveryWarehouseId is int warehouseId ? await warehouses.GetAsync(warehouseId, ct).ConfigureAwait(false) : null;
        var number = h.Number ?? string.Empty;
        using (var pdf = new MemoryStream(printer.Print(detail, company, warehouse?.Name), writable: false))
        {
            var attachmentId = await attachments.SaveAsync(PurchaseDocumentTypes.PurchaseOrder, orderId, $"Comanda {number.Replace('/', '-')} revizia {h.Revision}.pdf",
                "application/pdf", pdf, ct).ConfigureAwait(false);
            if (byEmail)
            {
                var body = $"""
                    Stimați parteneri,

                    Vă transmitem atașat comanda {number}, revizia {h.Revision}, care înlocuiește revizia {h.Revision - 1}. Vă rugăm să confirmați modificările.

                    Cu stimă,
                    {h.BuyerName}
                    {company.Name}
                    """;
                await email.EnqueueAsync(new EmailRequest(recipient!.Trim(), null, $"Comanda {number} · Revizia {h.Revision} · {company.Name}", body, false, [attachmentId],
                    PurchaseDocumentTypes.PurchaseOrder, orderId), ct).ConfigureAwait(false);
            }
        }

        var revision = (await store.ListRevisionsAsync(companyId, orderId, ct).ConfigureAwait(false)).FirstOrDefault();
        await outbox.EnqueueAsync(new ComandaFurnizorModificata(orderId, number, h.Revision, revision?.NetAmountRonBefore ?? h.NetAmountRon, revision?.NetAmountRonAfter ?? h.NetAmountRon,
            [.. detail.Lines.Select(l => new OrderEventLine(l.ItemVariantId, l.QtyBase, [.. l.Schedules.Select(s => new OrderEventSchedule(s.RequestedDate, s.Qty))]))])
            { CompanyId = companyId, CorrelationId = context.CorrelationId }, ct).ConfigureAwait(false);
    }

    public async Task SendCancellationAsync(long orderId, string reason, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var detail = await store.GetAsync(companyId, orderId, ct).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        var h = detail.Header;
        var supplier = await supplierTerms.GetAsync(companyId, h.PartnerId, ct).ConfigureAwait(false);
        var recipient = PurchaseOrderRules.Recipient(h.SupplierEmail, supplier.OrderEmail, supplier.PartnerEmail);
        if (string.IsNullOrWhiteSpace(recipient))
        {
            return;
        }

        var company = await companies.GetAtAsync(companyId, h.DocDate, ct).ConfigureAwait(false);
        var body = $"""
            Stimați parteneri,

            Comanda {h.Number} din {h.DocDate.ToString("dd.MM.yyyy", Romanian)} a fost anulată. Motiv: {reason}

            Cu stimă,
            {h.BuyerName}
            {company.Name}
            """;
        await email.EnqueueAsync(new EmailRequest(recipient.Trim(), null, $"Comanda {h.Number} anulată · {company.Name}", body, false, [], PurchaseDocumentTypes.PurchaseOrder, orderId), ct)
            .ConfigureAwait(false);
    }

    public async Task<PurchaseOrderSent?> SendIfAutomaticAsync(long orderId, CancellationToken ct)
    {
        var detail = await store.GetAsync(context.CompanyId, orderId, ct).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        var data = await store.LoadLineDataAsync(context.CompanyId, detail.Header.PartnerId, [], ct).ConfigureAwait(false);
        var supplier = await supplierTerms.GetAsync(context.CompanyId, detail.Header.PartnerId, ct).ConfigureAwait(false);
        return PurchaseOrderRules.ShouldAutoSend(data.Settings.SendMode, PurchaseOrderRules.Recipient(detail.Header.SupplierEmail, supplier.OrderEmail, supplier.PartnerEmail))
            ? await SendAsync(orderId, ct).ConfigureAwait(false)
            : null;
    }
}

/// <summary>IPurchaseApprovalService (A2 6) peste procedurile de aprobare.</summary>
public sealed class PurchaseApprovalService(IPurchaseOrderStore store) : IPurchaseApprovalService
{
    public Task<ApprovalPlan> PlanAsync(int companyId, string documentType, long documentId, CancellationToken ct) => store.PlanAsync(companyId, documentType, documentId, ct);

    public Task<IReadOnlyList<PendingApprovalDto>> ListPendingForUserAsync(int companyId, int userId, CancellationToken ct) => store.ListPendingAsync(companyId, userId, ct);
}

/// <summary>IPurchaseOrderSupply (A1 6, A3 3.3): ce e inca de primit pe comenzile trimise, pe livrare, cu starea confirmarii.</summary>
public sealed class PurchaseOrderSupply(IPurchaseOrderStore store) : IPurchaseOrderSupply
{
    public Task<IReadOnlyList<PurchaseSupplyRow>> GetOpenSupplyAsync(int companyId, IReadOnlyCollection<int> itemVariantIds, int? warehouseId, CancellationToken ct) =>
        store.GetOpenSupplyAsync(companyId, itemVariantIds, warehouseId, ct);
}

/// <summary>IPurchaseCommitments (A3 4.8): comandat si nefacturat, cu TVA, la data estimata a platii, pentru prognoza F5.</summary>
public sealed class PurchaseCommitments(IPurchaseOrderStore store) : IPurchaseCommitments
{
    public Task<IReadOnlyList<PurchaseCommitmentRow>> GetOpenAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct) =>
        store.GetOpenCommitmentsAsync(companyId, from, to, ct);
}

internal static class OrderErrors
{
    public static ErpException NotFound() => new(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Comanda nu există.");
}

internal static class OrderDays
{

    /// <summary>Ziua calendaristica din Romania, pentru „intarziat” si „saptamana aceasta” (NET-15).</summary>
    public static DateOnly Today(TimeProvider time) => RomaniaTime.Today(time);
}

internal sealed class GetPurchaseOrderAwardHandler(IPurchaseOrderStore store, ICurrentContext context) : IQueryHandler<GetPurchaseOrderAward, IReadOnlyList<OrderAwardRow>>
{
    public Task<IReadOnlyList<OrderAwardRow>> Handle(GetPurchaseOrderAward request, CancellationToken cancellationToken) =>
        store.AwardSnapshotAsync(context.CompanyId, request.Id, cancellationToken);
}
