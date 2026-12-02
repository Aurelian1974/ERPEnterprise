using System.Globalization;
using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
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

        return proposed is not null && Math.Round(enteredPrice.Value, 6) == Math.Round(proposed.UnitPrice, 6)
            ? (enteredPrice.Value, enteredDiscount ?? proposed.DiscountPct, (OrderPriceSource)proposed.Source, proposed.UnitPrice)
            : (enteredPrice.Value, enteredDiscount ?? 0m, OrderPriceSource.Manual, proposed?.UnitPrice);
    }

    /// <summary>Comanda cu aprobare automata pleaca singura (OrderSendMode = 2) doar daca furnizorul are canal de trimitere: email sau telefon.</summary>
    public static bool ShouldAutoSend(byte sendMode, string? recipient, byte orderChannel) =>
        sendMode == 2 && (orderChannel == 3 || !string.IsNullOrWhiteSpace(recipient));
}

internal sealed class ListPurchaseOrdersHandler(IPurchaseOrderStore store, ICurrentContext context, TimeProvider time) : IQueryHandler<ListPurchaseOrders, IReadOnlyList<PurchaseOrderRow>>
{
    public Task<IReadOnlyList<PurchaseOrderRow>> Handle(ListPurchaseOrders request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.View, request.PartnerId, request.BuyerUserId, OrderDays.Today(time), cancellationToken);
}

internal sealed class GetPurchaseOrderHandler(IPurchaseOrderStore store, ICurrentContext context) : IQueryHandler<GetPurchaseOrder, PurchaseOrderDetail>
{
    public async Task<PurchaseOrderDetail> Handle(GetPurchaseOrder request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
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

internal sealed class GetApprovalRulesHandler(IPurchaseOrderStore store, ICurrentContext context) : IQueryHandler<GetApprovalRules, IReadOnlyList<ApprovalRuleDto>>
{
    public Task<IReadOnlyList<ApprovalRuleDto>> Handle(GetApprovalRules request, CancellationToken cancellationToken) =>
        store.ListRulesAsync(context.CompanyId, request.DocumentType, cancellationToken);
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

internal sealed class SavePurchaseOrderHandler(IPurchaseOrderStore store, ISupplierPriceProvider prices, IExchangeRateProvider rates, IPrecisionService precision,
    IWarehouseLookup warehouses, ICurrentContext context, IAuditScope audit) : ICommandHandler<SavePurchaseOrder, PurchaseOrderSaved>
{
    public async Task<PurchaseOrderSaved> Handle(SavePurchaseOrder request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var warehouse = await warehouses.GetAsync(request.DeliveryWarehouseId, cancellationToken).ConfigureAwait(false);
        if (warehouse is null || warehouse.CompanyId != companyId || !warehouse.IsActive || warehouse.IsBlocked)
        {
            throw new ErpException(ErpErrorKind.Conflict, "PURCH_ORDER_WAREHOUSE_INVALID", "Gestiunea de livrare nu există în firmă, este inactivă sau blocată.");
        }

        var data = await store.LoadLineDataAsync(companyId, request.PartnerId, [.. request.Lines.Select(l => new OrderItemKey(l.ItemVariantId, l.UomId)).Distinct()],
            cancellationToken).ConfigureAwait(false);
        var terms = data.Terms;
        var currency = (request.CurrencyCode ?? terms?.CurrencyCode ?? "RON").ToUpperInvariant();
        var requestedDate = request.RequestedDate ?? request.DocDate.AddDays(terms?.LeadTimeDays ?? 0);
        var items = data.Items.ToDictionary(i => (i.ItemVariantId, i.RequestedUomId));
        var info = await precision.ResolveAsync(companyId, null, null, cancellationToken).ConfigureAwait(false);

        var resolved = new List<(OrderLineInput Line, OrderItemData Item, decimal QtyBase)>();
        foreach (var line in request.Lines)
        {
            if (!items.TryGetValue((line.ItemVariantId, line.UomId), out var item))
            {
                throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_REFERENCE", "O linie are o variantă de articol inexistentă.");
            }

            if (item.FactorToBase is not { } factor || factor <= 0)
            {
                throw new ErpException(ErpErrorKind.Validation, "PURCH_UOM_NOT_IN_ITEM_SET", "O linie are o unitate de măsură care nu face parte din setul articolului.");
            }

            resolved.Add((line, item, precision.RoundQuantity(line.Qty * factor, info)));
        }

        var proposals = await prices.ProposeAsync(companyId, request.PartnerId, request.DocDate, currency,
            [.. resolved.Select(r => (r.Line.ItemVariantId, r.Item.UomId, r.Line.Qty))], cancellationToken).ConfigureAwait(false);

        var warnings = new List<string>();
        var saved = new List<OrderLineSave>();
        decimal net = 0m, vat = 0m;
        for (var i = 0; i < resolved.Count; i++)
        {
            var (line, item, qtyBase) = resolved[i];
            var proposed = proposals.TryGetValue(i, out var p) ? p : null;
            var (unitPrice, discount, source, proposedPrice) = PurchaseOrderRules.ChoosePrice(line.UnitPrice, line.DiscountPct, proposed);
            if (line.UnitPrice is null && proposed is null)
            {
                warnings.Add($"Linia {i + 1} ({item.VariantCode}) nu are preț propus; introduceți prețul.");
            }

            var vatRateId = line.VatRateId ?? item.VatRateId;
            decimal vatPercent;
            if (vatRateId == item.VatRateId)
            {
                vatPercent = item.VatPercent;
            }
            else if (!context.HasPermission(PurchasingPermissions.OrderEditVat))
            {
                throw new ErpException(ErpErrorKind.Forbidden, "PURCH_ORDER_VAT_NOT_ALLOWED", "Schimbarea cotei de TVA pe linie cere dreptul Purch.Order.EditVat.");
            }
            else if (!data.VatPercents.TryGetValue(vatRateId, out vatPercent))
            {
                throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_REFERENCE", "O linie are o cotă de TVA inexistentă.");
            }

            var lineNet = precision.RoundAmount(line.Qty * unitPrice * (1m - (discount / 100m)), info);
            net += lineNet;
            vat += precision.RoundAmount(lineNet * vatPercent / 100m, info);

            if (item.MinOrderQty is { } min && item.CatalogUomId == item.UomId && line.Qty < min)
            {
                warnings.Add($"Linia {i + 1} ({item.VariantCode}): cantitatea este sub minimul furnizorului ({min.ToString("0.######", CultureInfo.InvariantCulture)}).");
            }

            if (item.OrderMultiple is { } multiple && item.CatalogUomId == item.UomId && multiple > 0 && line.Qty % multiple != 0)
            {
                warnings.Add($"Linia {i + 1} ({item.VariantCode}): cantitatea nu este multiplu de {multiple.ToString("0.######", CultureInfo.InvariantCulture)}.");
            }

            IReadOnlyList<OrderScheduleInput> schedules = line.Schedules is { Count: > 0 }
                ? [.. line.Schedules.Select((s, n) => s with { Seq = (short)(n + 1) })]
                : [new OrderScheduleInput(1, requestedDate, line.Qty)];
            saved.Add(new OrderLineSave(i + 1, line.ItemVariantId, item.UomId, line.Qty, qtyBase, unitPrice, discount, (byte)source, null, proposedPrice, line.PriceReason?.Trim(),
                vatRateId, lineNet, item.SupplierItemCode, line.CostCenterId, line.ProjectId, schedules));
        }

        var rate = currency == "RON" ? 1m : (await rates.GetRateAsync(currency, request.DocDate, cancellationToken).ConfigureAwait(false)).PerUnit;
        var netRon = precision.RoundAmount(net * rate, info);
        var paymentDays = request.PaymentTermDays ?? terms?.PaymentTermDays ?? 30;
        if (paymentDays > 60)
        {
            warnings.Add("Termenul de plată depășește 60 de zile (Legea 72/2013).");
        }

        if (terms?.MinOrderAmount is { } minAmount && terms.CurrencyCode == currency && net < minAmount)
        {
            warnings.Add($"Valoarea comenzii este sub valoarea minimă a furnizorului ({minAmount.ToString("N2", CultureInfo.GetCultureInfo("ro-RO"))} {currency}).");
        }

        var order = new OrderSave(request.Id, request.TransactionTypeId, request.DocDate, request.PartnerId, request.BuyerUserId ?? terms?.BuyerUserId ?? context.UserId, currency,
            paymentDays, request.AdvancePct ?? 0m, request.Incoterm ?? terms?.Incoterm, request.IncotermPlace ?? terms?.IncotermPlace,
            request.TransportModeCode ?? terms?.TransportModeCode, request.DeliveryWarehouseId, requestedDate, request.SupplierEmail ?? terms?.OrderEmail,
            request.Language ?? "ro", request.NoteToSupplier, request.InternalNote, terms?.ConfirmationRequired ?? data.Settings.ConfirmationRequired, net, vat, net + vat, netRon,
            saved, request.RowVersion);
        var (id, rowVersion) = await store.SaveAsync(companyId, order, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.PurchaseOrder", id, new { request.PartnerId, Currency = currency, NetAmount = net, NetAmountRon = netRon, Lines = saved.Count });
        return new PurchaseOrderSaved(id, rowVersion, warnings);
    }
}

internal sealed class SubmitPurchaseOrderHandler(IPurchaseOrderStore store, INumberSeriesService numbers, IPurchaseOrderSender sender, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SubmitPurchaseOrder, PurchaseOrderSubmitted>
{
    public async Task<PurchaseOrderSubmitted> Handle(SubmitPurchaseOrder request, CancellationToken cancellationToken)
    {
        var detail = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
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
            await sender.SendIfAutomaticAsync(result.Id, cancellationToken).ConfigureAwait(false);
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

internal sealed class DecidePurchaseApprovalHandler(IPurchaseOrderStore store, IPurchaseOrderSender sender, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<DecidePurchaseApproval, ApprovalDecided>
{
    public async Task<ApprovalDecided> Handle(DecidePurchaseApproval request, CancellationToken cancellationToken)
    {
        var result = await store.DecideAsync(context.CompanyId, request.DocumentType, request.DocumentId, context.UserId, request.Decision, request.Comment, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Purch.PurchaseOrder", request.DocumentId, new { Decision = request.Decision.ToString(), Status = result.Status.ToString(), result.CurrentLevel });
        if (result.Status == PurchaseOrderStatus.Approved)
        {
            await sender.SendIfAutomaticAsync(result.DocumentId, cancellationToken).ConfigureAwait(false);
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
    IEmailOutbox email, IOutbox outbox, ICompanyDirectory companies, IWarehouseLookup warehouses, ICurrentContext context) : IPurchaseOrderSender
{
    private static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");

    public async Task<PurchaseOrderSent> SendAsync(long orderId, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var sent = await store.SendAsync(companyId, orderId, context.UserId, ct).ConfigureAwait(false);
        var detail = await store.GetAsync(companyId, orderId, ct).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        var h = detail.Header;
        var supplier = await supplierTerms.GetAsync(companyId, h.PartnerId, ct).ConfigureAwait(false);
        var byPhone = supplier.OrderChannel == 3;
        var recipient = h.SupplierEmail ?? supplier.OrderEmail;
        if (!byPhone && string.IsNullOrWhiteSpace(recipient))
        {
            throw new ErpException(ErpErrorKind.Conflict, "PURCH_ORDER_NO_RECIPIENT", "Furnizorul nu are adresă de email pentru comenzi; completați-o pe comandă sau în condițiile lui.");
        }

        var company = await companies.GetAtAsync(companyId, h.DocDate, ct).ConfigureAwait(false);
        var warehouse = await warehouses.GetAsync(h.DeliveryWarehouseId, ct).ConfigureAwait(false);
        var number = h.Number ?? sent.Number;
        using (var pdf = new MemoryStream(printer.Print(detail, company, warehouse?.Name), writable: false))
        {
            var attachmentId = await attachments.SaveAsync(PurchaseDocumentTypes.PurchaseOrder, orderId, $"Comanda {number.Replace('/', '-')}.pdf", "application/pdf", pdf, ct)
                .ConfigureAwait(false);
            if (!byPhone)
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

    public async Task<PurchaseOrderSent?> SendIfAutomaticAsync(long orderId, CancellationToken ct)
    {
        var detail = await store.GetAsync(context.CompanyId, orderId, ct).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        var data = await store.LoadLineDataAsync(context.CompanyId, detail.Header.PartnerId, [], ct).ConfigureAwait(false);
        return PurchaseOrderRules.ShouldAutoSend(data.Settings.SendMode, detail.Header.SupplierEmail ?? data.Terms?.OrderEmail, data.Terms?.OrderChannel ?? 1)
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

internal static class OrderErrors
{
    public static ErpException NotFound() => new(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Comanda nu există.");
}

internal static class OrderDays
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Bucharest");

    /// <summary>Ziua calendaristica din Romania, pentru „intarziat” si „saptamana aceasta” (NET-15).</summary>
    public static DateOnly Today(TimeProvider time) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), Zone).DateTime);
}
