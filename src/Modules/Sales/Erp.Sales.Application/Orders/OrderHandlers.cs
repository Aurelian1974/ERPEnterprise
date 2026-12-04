using Erp.Core.Contracts;
using Erp.Sales.Application.Credit;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.Orders;

internal static class OrderErrors
{
    public static ErpException NotFound() => new(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Comanda nu există sau nu este în portofoliul dumneavoastră.");

    public static ErpException Locked(string message) => new(ErpErrorKind.Conflict, "SALES_DOCUMENT_LOCKED", message);

    public static DocumentRef Ref(long id) => new(SalesDocumentTypes.Module, SalesDocumentTypes.Order, id);
}

/// <summary>
/// Data promisa pe livrari (V3 3.9, regula 7; V3-A8): din disponibilul proiectat al Stocurilor (S5) pe gestiunea liniei, cu partea proprie a liniei adaugata
/// la revizie. Data scrisa de mana mai devreme decat calculul (sau fara calcul) cere Sales.Order.PromiseOverride (52218); in modul strict (PromiseMode 2),
/// si o data promisa dupa cea ceruta. Fara date de stoc (Stocurile inactive, articol nestocabil), data promisa este data ceruta.
/// </summary>
public sealed class OrderPromises(IStockLedger ledger, ICurrentContext context)
{
    public async Task<(IReadOnlyList<OrderSchedulePromise> Promises, IReadOnlyList<string> Warnings)> CalculateAsync(SalesOrderDetail order, OrderSettings settings,
        DateOnly today, IReadOnlyDictionary<long, decimal> ownQty, CancellationToken ct)
    {
        var promises = new List<OrderSchedulePromise>();
        var warnings = new List<string>();
        var canOverride = context.HasPermission(SalesPermissions.OrderPromiseOverride);
        var horizonEnd = today.AddDays(settings.ReservationHorizonDays);
        foreach (var line in order.Lines.Where(l => l.Kind == QuoteLineKind.Item && l.OpenQtyBase > 0 && l.Schedules.Count > 0))
        {
            var warehouseId = line.WarehouseId ?? order.Header.WarehouseId;
            IReadOnlyList<DateOnly?> computed;
            if (line.IsStockable && ledger.IsEnabled)
            {
                var projected = await ledger.GetProjectedAvailabilityAsync(context.CompanyId, null, warehouseId, line.ItemVariantId!.Value, today,
                    settings.PromiseHorizonDays, ct).ConfigureAwait(false);
                computed = projected.Count == 0
                    ? [.. line.Schedules.Select(s => (DateOnly?)s.RequestedDate)]
                    : PromiseCalculator.Calculate(projected, ownQty.GetValueOrDefault(line.Id), [.. line.Schedules.Select(s => (s.RequestedDate, s.QtyBase))],
                        settings.PickLeadDays, today);
            }
            else
            {
                computed = [.. line.Schedules.Select(s => (DateOnly?)s.RequestedDate)];
            }

            for (var i = 0; i < line.Schedules.Count; i++)
            {
                var s = line.Schedules[i];
                var calc = computed[i];
                DateOnly? promised;
                DateOnly? risk = null;
                if (s.IsPromiseManual && s.PromisedDate is { } manual)
                {
                    if ((calc is null || manual < calc) && !canOverride)
                    {
                        throw new ErpException(ErpErrorKind.Forbidden, "SALES_PROMISE_TOO_EARLY",
                            $"Data promisă {manual:dd.MM.yyyy} a liniei {line.LineNo} e mai devreme decât acoperirea din stoc; cere dreptul Sales.Order.PromiseOverride.");
                    }

                    promised = manual;
                    risk = calc is { } c && c > manual ? c : null;
                }
                else
                {
                    promised = calc;
                }

                if (promised is null)
                {
                    if (settings.PromiseMode == 2 && !canOverride)
                    {
                        throw new ErpException(ErpErrorKind.Forbidden, "SALES_PROMISE_TOO_EARLY",
                            $"Linia {line.LineNo} ({line.VariantCode}) nu are acoperire în orizontul de {settings.PromiseHorizonDays} zile; scrieți data promisă (dreptul Sales.Order.PromiseOverride).");
                    }

                    warnings.Add($"Linia {line.LineNo} ({line.VariantCode}): fără acoperire în orizontul de {settings.PromiseHorizonDays} zile; data promisă rămâne necompletată.");
                }
                else if (promised > s.RequestedDate)
                {
                    if (settings.PromiseMode == 2 && !canOverride)
                    {
                        throw new ErpException(ErpErrorKind.Forbidden, "SALES_PROMISE_TOO_EARLY",
                            $"Linia {line.LineNo} ({line.VariantCode}) se poate promite abia pe {promised:dd.MM.yyyy}, după data cerută; cere dreptul Sales.Order.PromiseOverride.");
                    }

                    warnings.Add($"Linia {line.LineNo} ({line.VariantCode}): data promisă {promised:dd.MM.yyyy} este după data cerută {s.RequestedDate:dd.MM.yyyy}.");
                }

                var inHorizon = settings.ReserveOnConfirm && line.IsStockable && s.RequestedDate <= horizonEnd;
                promises.Add(new OrderSchedulePromise(s.Id, promised, s.IsPromiseManual && s.PromisedDate is not null, risk, inHorizon));
            }
        }

        return (promises, warnings);
    }
}

/// <summary>
/// Rezervarea ferma a comenzii (V3 3.9, S5): pe fiecare linie stocabila deschisa a comenzii confirmate, cantitatea livrarilor intrate in orizont
/// (ReservationHorizonDays), cu prioritatea comenzii, data primei livrari si expirarea la ultima livrare rezervata + ReservationExpiryDays. Livrarile din
/// afara orizontului raman cerere (IProjectedFlowSource) si intra in rezervare la jobul zilnic. Liniile inchise, scoase sau anulate se elibereaza.
/// </summary>
public sealed class OrderReservations(IStockLedger ledger, ICurrentContext context)
{
    public async Task SyncAsync(SalesOrderDetail order, OrderSettings settings, DateOnly today, IReadOnlyCollection<long> removedLineIds, CancellationToken ct)
    {
        var h = order.Header;
        foreach (var id in removedLineIds)
        {
            await ledger.ReleaseAsync(context.CompanyId, SalesDocumentTypes.Module, id, ReleaseReason.LineCancelled, ct).ConfigureAwait(false);
        }

        var horizonEnd = today.AddDays(settings.ReservationHorizonDays);
        foreach (var line in order.Lines.Where(l => l.Kind == QuoteLineKind.Item))
        {
            var due = line.Schedules.Where(s => s.RequestedDate <= horizonEnd).ToList();
            var qty = Math.Min(due.Sum(s => s.QtyBase), line.OpenQtyBase);
            if (h.Status != SalesOrderStatus.Confirmed || !settings.ReserveOnConfirm || !line.IsStockable || qty <= 0)
            {
                await ledger.ReleaseAsync(context.CompanyId, SalesDocumentTypes.Module, line.Id,
                    line.ClosedQtyBase > 0 ? ReleaseReason.Manual : ReleaseReason.LineCancelled, ct).ConfigureAwait(false);
                continue;
            }

            var last = due.Max(s => s.RequestedDate);
            await ledger.ReserveAsync(new ReservationRequest(context.CompanyId, SalesDocumentTypes.Module, SalesDocumentTypes.Order, h.Id, line.Id, null,
                line.WarehouseId ?? h.WarehouseId, line.ItemVariantId!.Value, null, null, qty, ReservationKind.Firm, h.PartnerId, due.Min(s => s.RequestedDate),
                h.ReservationPriority, last.AddDays(settings.ReservationExpiryDays + 1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), AllowWaiting: true), ct)
                .ConfigureAwait(false);
        }
    }

    public async Task ReleaseAllAsync(SalesOrderDetail order, ReleaseReason reason, CancellationToken ct)
    {
        foreach (var line in order.Lines.Where(l => l.Kind == QuoteLineKind.Item))
        {
            await ledger.ReleaseAsync(context.CompanyId, SalesDocumentTypes.Module, line.Id, reason, ct).ConfigureAwait(false);
        }
    }
}

/// <summary>Legaturile comenzii cu oferta (Nucleu 3.6.2, grupul ORDER): in ciorna la salvare (setul complet se inlocuieste), active la confirmare.</summary>
public sealed class OrderLinks(IDocumentLinkService links, ICurrentContext context)
{
    public async Task SyncDraftAsync(SalesOrderDetail order, CancellationToken ct)
    {
        if (order.Header.SourceQuoteId is not { } quoteId)
        {
            return;
        }

        var requests = order.Lines.Where(l => l.QuoteLineId is not null && l.QtyBase is > 0)
            .Select(l => new LinkRequest(new SourceLineKey(SalesDocumentTypes.Module, SalesDocumentTypes.Quote, quoteId, l.QuoteLineId, SalesConsumptionGroups.Order),
                l.Id, l.QtyBase, null, null))
            .ToList();
        await links.ConsumeAsync(context.CompanyId, OrderErrors.Ref(order.Header.Id), order.Header.TransactionTypeId, requests, LinkState.Draft, ct)
            .ConfigureAwait(false);
    }
}

/// <summary>Evenimentele comenzii: liniile stocabile deschise cu livrarile lor.</summary>
internal static class OrderEvents
{
    public static IReadOnlyList<SalesOrderEventLine> Lines(SalesOrderDetail order) =>
    [
        .. order.Lines.Where(l => l.Kind == QuoteLineKind.Item && l.ItemVariantId is not null).Select(l => new SalesOrderEventLine(l.Id, l.ItemVariantId!.Value,
            l.WarehouseId ?? order.Header.WarehouseId, l.OpenQtyBase,
            [.. l.Schedules.Select(s => new SalesOrderEventSchedule(s.Id, s.RequestedDate, s.PromisedDate, s.QtyBase))])),
    ];

    public static Task ModifiedAsync(IOutbox outbox, ICurrentContext context, SalesOrderDetail order, string change, CancellationToken ct) =>
        order.Header.Number is null
            ? Task.CompletedTask
            : outbox.EnqueueAsync(new ComandaVanzareModificata(order.Header.Id, order.Header.Number, order.Header.Revision, change, Lines(order),
                order.Header.CreditHold, order.Header.AdvanceHold) { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, ct);
}

/// <summary>
/// Reverificarea creditului comenzilor oprite (V3 5.2): la FacturaAchitata a clientului sau la cerere. Comanda e deja in expunere (confirmata);
/// verificarea care trece ridica CreditHold si publica ComandaVanzareModificata.
/// </summary>
public sealed class CreditHoldRechecker(ISalesOrderStore store, ICreditCheck credit, IOutbox outbox, ICurrentContext context, TimeProvider time)
{
    public async Task<int> RecheckAsync(int partnerId, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var lifted = 0;
        foreach (var id in await store.CreditHoldOrdersAsync(companyId, partnerId, ct).ConfigureAwait(false))
        {
            var order = await store.GetAsync(companyId, id, context.UserId, today, ct).ConfigureAwait(false);
            if (order is null || !order.Header.CreditHold)
            {
                continue;
            }

            var check = await credit.CheckAsync(companyId, new CreditCheckRequest(partnerId, CreditCheckPoint.OrderConfirm, order.Header.TotalAmountRon, true,
                SalesDocumentTypes.Order, id, false), ct).ConfigureAwait(false);
            if (check.Outcome == CreditCheckOutcome.Hold)
            {
                continue;
            }

            await store.SetCreditHoldAsync(companyId, id, false, null, context.UserId, ct).ConfigureAwait(false);
            var updated = await store.GetAsync(companyId, id, context.UserId, today, ct).ConfigureAwait(false) ?? order;
            await OrderEvents.ModifiedAsync(outbox, context, updated, "CreditHoldReleased", ct).ConfigureAwait(false);
            lifted++;
        }

        return lifted;
    }
}

internal sealed class SaveSalesOrderHandler(ISalesOrderStore store, OrderBuilder builder, OrderLinks links, IQuoteStore quotes, ITransactionTypeService transactions,
    ICurrentContext context, IAuditScope audit, TimeProvider time) : ICommandHandler<SaveSalesOrder, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(SaveSalesOrder request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        int transactionTypeId;
        QuoteDetail? quote = null;
        if (request.Id is { } id)
        {
            var existing = await store.GetAsync(companyId, id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
            if (existing.Header.Status != SalesOrderStatus.Draft)
            {
                throw OrderErrors.Locked("Comanda confirmată se modifică doar prin revizie, iar una închisă sau anulată nu se mai modifică.");
            }

            transactionTypeId = existing.Header.TransactionTypeId;
            if (existing.Header.SourceQuoteId is { } quoteId)
            {
                quote = await quotes.GetAsync(companyId, quoteId, context.UserId, today, cancellationToken).ConfigureAwait(false);
                if (quote is not null && quote.Header.PartnerId != request.PartnerId)
                {
                    throw new ErpException(ErpErrorKind.Conflict, "SALES_ORDER_KEY_LOCKED", "Clientul comenzii din ofertă este cel al ofertei.");
                }
            }
        }
        else
        {
            transactionTypeId = await SalesTransactions.RequireManualAsync(transactions, companyId, request.TransactionTypeId, SalesDocumentTypes.Order, cancellationToken)
                .ConfigureAwait(false);
        }

        var build = await builder.BuildAsync(request, transactionTypeId, quote, null, cancellationToken).ConfigureAwait(false);
        var (orderId, rowVersion) = await store.SaveAsync(companyId, build.Order, context.UserId, today, cancellationToken).ConfigureAwait(false);
        if (quote is not null)
        {
            var saved = await store.GetAsync(companyId, orderId, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
            await links.SyncDraftAsync(saved, cancellationToken).ConfigureAwait(false);
        }

        var o = build.Order;
        audit.Describe("Sales.Order", orderId, new { o.PartnerId, o.CurrencyCode, o.Totals.NetAmount, Lines = o.Lines.Count });
        return new SalesDocumentSaved(orderId, rowVersion, build.Warnings);
    }
}

/// <summary>Transformarea ofertei in comanda (V3 4.4): tranzactia CV-OV, liniile acceptate sau principale cu preturile si livrarile lor.</summary>
internal sealed class CreateSalesOrderFromQuoteHandler(ISalesOrderStore store, IQuoteStore quotes, OrderBuilder builder, OrderLinks links,
    ITransactionTypeService transactions, ICurrentContext context, IAuditScope audit, TimeProvider time) : ICommandHandler<CreateSalesOrderFromQuote, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(CreateSalesOrderFromQuote request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var quote = await quotes.GetAsync(companyId, request.QuoteId, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw QuoteErrors.NotFound();
        var h = quote.Header;
        if (h.Status == QuoteStatus.Expired || (h.Status == QuoteStatus.Sent && h.ValidUntil < today))
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_QUOTE_EXPIRED", "Oferta a expirat; prelungiți-o printr-o revizie înainte de comandă.");
        }

        if (h.Status is not (QuoteStatus.Sent or QuoteStatus.Accepted) || (h.Kind == QuoteKind.Framework && h.Status != QuoteStatus.Accepted))
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_QUOTE_STATE_FOR_ORDER",
                "Comanda se face dintr-o ofertă trimisă și valabilă sau acceptată (oferta cadru doar după acceptare).");
        }

        var visible = (await transactions.ListForUserAsync(companyId, SalesDocumentTypes.Order, cancellationToken).ConfigureAwait(false))
            .Where(t => t.Mode == TransactionMode.FromSource && t.Behavior == "SalesOrder.FromQuote").ToList();
        var transaction = (request.TransactionTypeId is { } chosen ? visible.FirstOrDefault(t => t.Id == chosen) : visible.FirstOrDefault(t => t.IsDefault) ?? visible.FirstOrDefault())
            ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_NO_ACTIVE_TRANSACTION", "Nu aveți o tranzacție activă pentru comanda din ofertă (CV-OV).");

        var accepted = h.Status == QuoteStatus.Accepted;
        var lines = new List<OrderLineInput>();
        foreach (var l in quote.Lines.OrderBy(l => l.LineNo))
        {
            if (l.Kind == QuoteLineKind.Text)
            {
                lines.Add(new OrderLineInput(null, QuoteLineKind.Text, null, null, null, l.Description, null, 0m, null, null, null, null));
                continue;
            }

            var included = accepted ? l.IsAccepted == true : l.IsPrincipal && !l.IsOptional;
            if (!included)
            {
                continue;
            }

            var qty = accepted && l.AcceptedQty is { } a ? a : l.Qty!.Value;
            IReadOnlyList<OrderScheduleInput>? schedules = l.Schedules.Count > 0 && l.Schedules.Sum(s => s.Qty) == qty
                ? [.. l.Schedules.Select(s => new OrderScheduleInput(s.RequestedDate < today ? today : s.RequestedDate, s.Qty))]
                : null;
            lines.Add(new OrderLineInput(null, QuoteLineKind.Item, l.ItemVariantId, l.UomId, qty, l.Description, l.UnitPrice, l.ManualDiscountPct, null, null, l.Id,
                schedules));
        }

        if (!lines.Any(l => l.Kind == QuoteLineKind.Item))
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_QUOTE_STATE_FOR_ORDER", "Oferta nu are linii acceptate de transformat în comandă.");
        }

        var requested = h.RequestedDate is { } r && r >= today ? r : (DateOnly?)null;
        var save = new SaveSalesOrder(null, transaction.Id, today, h.PartnerId, request.DeliveryPointId ?? h.DeliveryPointId, h.SalesAgentId, h.SalesChannelId,
            request.CustomerOrderRef ?? h.AcceptanceRef, request.CustomerOrderDate ?? h.AcceptedAt, h.CurrencyCode, h.PriceListId, h.PaymentTermDays,
            h.PaymentMethodId, h.ShippingMethodId, h.Incoterm, h.IncotermPlace, h.WarehouseId, requested, null, null, null, h.NoteToCustomer, null, null, lines, null);
        var build = await builder.BuildAsync(save, transaction.Id, quote, null, cancellationToken).ConfigureAwait(false);
        var (orderId, rowVersion) = await store.SaveAsync(companyId, build.Order, context.UserId, today, cancellationToken).ConfigureAwait(false);
        var order = await store.GetAsync(companyId, orderId, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        await links.SyncDraftAsync(order, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Order", orderId, new { FromQuote = request.QuoteId, h.Number, build.Order.Totals.NetAmount, Lines = build.Order.Lines.Count });
        return new SalesDocumentSaved(orderId, rowVersion, build.Warnings);
    }
}

internal sealed class DeleteSalesOrderHandler(ISalesOrderStore store, IDocumentLinkService links, ICurrentContext context, IAuditScope audit, TimeProvider time)
    : ICommandHandler<DeleteSalesOrder, bool>
{
    public async Task<bool> Handle(DeleteSalesOrder request, CancellationToken cancellationToken)
    {
        var order = await store.GetAsync(context.CompanyId, request.Id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
            ?? throw OrderErrors.NotFound();
        if (order.Header.SourceQuoteId is not null)
        {
            await links.DeactivateAsync(OrderErrors.Ref(request.Id), cancellationToken).ConfigureAwait(false);
        }

        await store.DeleteAsync(context.CompanyId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Order", request.Id, new { Deleted = true });
        return true;
    }
}

/// <summary>Confirmarea comenzii (V3 3.5, 4.4), atomic in tranzactia comenzii (V3-A13).</summary>
internal sealed class ConfirmSalesOrderHandler(ISalesOrderStore store, IQuoteStore quotes, QuoteReservations quoteReservations, ICustomerTermsProvider terms,
    ICreditCheck credit, INumberSeriesService numbers, OrderPromises promises, OrderReservations reservations, IDocumentLinkService links, IOutbox outbox,
    ICurrentContext context, IAuditScope audit, TimeProvider time) : ICommandHandler<ConfirmSalesOrder, SalesOrderConfirmation>
{
    public async Task<SalesOrderConfirmation> Handle(ConfirmSalesOrder request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var order = await store.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        var h = order.Header;
        if (h.Status != SalesOrderStatus.Draft)
        {
            throw OrderErrors.Locked("Se confirmă doar o comandă în ciornă.");
        }

        var warnings = new List<string>();
        var settings = await store.LoadSettingsAsync(companyId, h.PartnerId, cancellationToken).ConfigureAwait(false);
        var data = await quotes.LoadLineDataAsync(companyId, h.PartnerId, h.DocDate, [], cancellationToken).ConfigureAwait(false);
        if (data.Partner is not { IsCustomer: true })
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_PARTNER_NOT_CUSTOMER", "Partenerul nu are rolul de client; comanda nu se poate confirma.");
        }

        var effective = await terms.GetEffectiveAsync(companyId, h.PartnerId, cancellationToken).ConfigureAwait(false);
        if (effective.IsBlocked)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_CUSTOMER_BLOCKED", $"Clientul este blocat pentru comenzi noi: {effective.BlockReason}.");
        }

        if (h.CustomerOrderRef is null && settings.RequiresCustomerOrderRef)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_CUSTOMER_REF_REQUIRED", "Clientul cere referința comenzii lui; completați-o înainte de confirmare.");
        }

        if (h.CustomerOrderRef is { } reference && await store.CountCustomerRefAsync(companyId, h.PartnerId, reference, h.Id, cancellationToken).ConfigureAwait(false) > 0)
        {
            var message = $"Clientul are deja o comandă cu referința {reference}.";
            if (settings.DuplicateCustomerRefAction == 2)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_CUSTOMER_REF_DUPLICATE", message);
            }

            warnings.Add(message);
        }

        var items = order.Lines.Where(l => l.Kind == QuoteLineKind.Item).ToList();
        if (items.Count == 0)
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_LINE_QTY_INVALID", "Comanda nu are linii de articol.");
        }

        if (items.FirstOrDefault(l => l.UnitPrice is null) is { } unpriced)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_LINE_PRICE_MISSING", $"Linia {unpriced.LineNo} ({unpriced.VariantCode}) nu are preț.");
        }

        // Creditul (V1 4.3): comanda in ciorna nu e in expunere; deblocarea valabila se consuma aici.
        var check = await credit.CheckAsync(companyId, new CreditCheckRequest(h.PartnerId, CreditCheckPoint.OrderConfirm, h.TotalAmountRon, false,
            SalesDocumentTypes.Order, h.Id, true), cancellationToken).ConfigureAwait(false);
        if (check.ErrorCode == "SALES_CUSTOMER_BLOCKED")
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_CUSTOMER_BLOCKED", check.Reasons.FirstOrDefault() ?? "Clientul este blocat.");
        }

        var creditHold = check.Outcome == CreditCheckOutcome.Hold;
        CreditHoldReason? holdReason = null;
        if (creditHold)
        {
            holdReason = HoldReason(check.Exposure);
            warnings.Add("Comanda rămâne oprită pentru credit: " + string.Join(" ", check.Reasons));
        }
        else if (check.Outcome == CreditCheckOutcome.Warning)
        {
            warnings.AddRange(check.Reasons);
        }

        // Avansul (V3 3.6): procentul comenzii; cu avans cerut, comanda asteapta incasarea lui (V3.3, proforma de avans).
        var advanceAmount = Math.Round(h.TotalAmount * h.AdvancePct / 100m, 2, MidpointRounding.AwayFromZero);
        var advanceHold = advanceAmount > 0;

        var (scheduled, promiseWarnings) = await promises.CalculateAsync(order, settings, today, new Dictionary<long, decimal>(), cancellationToken).ConfigureAwait(false);
        warnings.AddRange(promiseWarnings);

        QuoteDetail? quote = null;
        long? approvalQuote = null;
        if (h.SourceQuoteId is { } quoteId)
        {
            quote = await quotes.GetAsync(companyId, quoteId, context.UserId, today, cancellationToken).ConfigureAwait(false);
            if (quote is not null && h.NetAmountRon <= quote.Header.MaxNetAmountRon)
            {
                approvalQuote = quoteId;
            }
        }

        var number = h.Number ?? (await numbers.NextAsync(companyId, SalesDocumentTypes.Order, h.DocDate, cancellationToken,
            choice: new NumberSeriesChoice(UserId: context.UserId)).ConfigureAwait(false)).Formatted;
        var state = await store.ConfirmAsync(companyId, h.Id, new OrderConfirmWrite(number, creditHold, holdReason, advanceAmount, advanceHold, h.NetAmountRon,
            approvalQuote, scheduled), request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);

        if (quote is not null)
        {
            await links.ActivateAsync(OrderErrors.Ref(h.Id), cancellationToken).ConfigureAwait(false);
            await CloseQuoteAsync(quote, order, today, cancellationToken).ConfigureAwait(false);
        }

        var confirmed = await store.GetAsync(companyId, h.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        await reservations.SyncAsync(confirmed, settings, today, [], cancellationToken).ConfigureAwait(false);
        await outbox.EnqueueAsync(new ComandaVanzareConfirmata(h.Id, number, h.PartnerId, h.DeliveryPointId, h.WarehouseId, OrderEvents.Lines(confirmed), creditHold,
            advanceHold) { CompanyId = companyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Order", h.Id, new { Number = number, h.TotalAmountRon, CreditHold = creditHold, check.ReleaseId, AdvanceHold = advanceHold });
        return new SalesOrderConfirmation(state.Id, state.Number, state.Status, state.Revision, state.RowVersion, creditHold, advanceHold, warnings);
    }

    internal static CreditHoldReason HoldReason(CreditExposure e)
    {
        var limit = e.CreditLimitAmount is { } l && e.TotalRon > l;
        var overdue = e.OverdueBlockDays > 0 && e.MaxOverdueDays > e.OverdueBlockDays;
        return limit && overdue ? CreditHoldReason.Both : overdue ? CreditHoldReason.Overdue : CreditHoldReason.Limit;
    }

    // Oferta trimisa devine acceptata prin comanda (liniile preluate, cu cantitatile comandate); rezervarea ei provizorie face loc celei ferme.
    private async Task CloseQuoteAsync(QuoteDetail quote, SalesOrderDetail order, DateOnly today, CancellationToken ct)
    {
        if (quote.Header.Status == QuoteStatus.Sent)
        {
            var ordered = order.Lines.Where(l => l.QuoteLineId is not null).GroupBy(l => l.QuoteLineId!.Value).ToDictionary(g => g.Key, g => g.Sum(l => l.Qty ?? 0m));
            var acceptance = new RecordQuoteAcceptance(quote.Header.Id, today, null, order.Header.CustomerOrderRef,
                [.. quote.Lines.Where(l => l.Kind == QuoteLineKind.Item).Select(l => new QuoteAcceptanceLine(l.Id, ordered.ContainsKey(l.Id),
                    ordered.TryGetValue(l.Id, out var q) ? q : null))], quote.Header.RowVersion);
            var state = await quotes.AcceptAsync(context.CompanyId, acceptance, today, context.UserId, ct).ConfigureAwait(false);
            await outbox.EnqueueAsync(new OfertaInchisa(quote.Header.Id, state.Number, QuoteOutcome.Accepted, null, null, quote.Header.NetAmountRon,
                quote.Header.MaxNetAmountRon, null) { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, ct).ConfigureAwait(false);
        }

        await quoteReservations.ReleaseAllAsync(quote, ct).ConfigureAwait(false);
    }
}

/// <summary>Revizia comenzii confirmate (V3 3.7, 4.7).</summary>
internal sealed class ReviseSalesOrderHandler(ISalesOrderStore store, OrderBuilder builder, OrderPromises promises, OrderReservations reservations,
    IDocumentLinkService links, ICreditCheck credit, IOutbox outbox, ICurrentContext context, IAuditScope audit, TimeProvider time)
    : ICommandHandler<ReviseSalesOrder, SalesOrderConfirmation>
{
    public async Task<SalesOrderConfirmation> Handle(ReviseSalesOrder request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var previous = await store.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        var p = previous.Header;
        if (p.Status != SalesOrderStatus.Confirmed)
        {
            throw OrderErrors.Locked("Se revizuiește doar o comandă confirmată; ciorna se modifică direct.");
        }

        var o = request.Order;
        if (o.PartnerId != p.PartnerId || (o.CurrencyCode is { } c && !c.Equals(p.CurrencyCode, StringComparison.OrdinalIgnoreCase))
            || (o.WarehouseId is { } w && w != p.WarehouseId))
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_ORDER_KEY_LOCKED", "Clientul, moneda și gestiunea comenzii nu se schimbă prin revizie; anulați-o și faceți alta.");
        }

        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_REVISION_REASON", "Motivul reviziei este obligatoriu.");
        }

        var build = await builder.BuildAsync(o with { Id = request.Id }, p.TransactionTypeId, null, previous, cancellationToken).ConfigureAwait(false);
        var state = await store.ReviseAsync(companyId, request.Id, request.Reason.Trim(), build.Order, context.UserId, today, cancellationToken).ConfigureAwait(false);
        var revised = await store.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();

        // Partea proprie a liniilor pastrate e deja in proiectat (rezervata sau cerere); cele scoase se elibereaza si li se dezactiveaza legaturile.
        var keptIds = revised.Lines.Select(l => l.Id).ToHashSet();
        var removed = previous.Lines.Where(l => !keptIds.Contains(l.Id)).Select(l => l.Id).ToList();
        var own = previous.Lines.Where(l => keptIds.Contains(l.Id) && l.Kind == QuoteLineKind.Item).ToDictionary(l => l.Id, l => l.OpenQtyBase);
        var settings = await store.LoadSettingsAsync(companyId, p.PartnerId, cancellationToken).ConfigureAwait(false);
        var warnings = new List<string>(build.Warnings);
        var (scheduled, promiseWarnings) = await promises.CalculateAsync(revised, settings, today, own, cancellationToken).ConfigureAwait(false);
        warnings.AddRange(promiseWarnings);
        await store.SetPromisesAsync(companyId, request.Id, scheduled, cancellationToken).ConfigureAwait(false);
        if (removed.Count > 0 && p.SourceQuoteId is not null)
        {
            await links.DeactivateAsync(OrderErrors.Ref(request.Id), cancellationToken, removed).ConfigureAwait(false);
        }

        // Valoarea crescuta se reverifica (comanda e deja in expunere cu valoarea noua).
        var creditHold = revised.Header.CreditHold;
        if (!creditHold && revised.Header.TotalAmountRon > p.TotalAmountRon)
        {
            var check = await credit.CheckAsync(companyId, new CreditCheckRequest(p.PartnerId, CreditCheckPoint.OrderConfirm, revised.Header.TotalAmountRon, true,
                SalesDocumentTypes.Order, request.Id, true), cancellationToken).ConfigureAwait(false);
            if (check.Outcome == CreditCheckOutcome.Hold)
            {
                state = await store.SetCreditHoldAsync(companyId, request.Id, true, ConfirmSalesOrderHandler.HoldReason(check.Exposure), context.UserId, cancellationToken)
                    .ConfigureAwait(false);
                creditHold = true;
                warnings.Add("Comanda revizuită rămâne oprită pentru credit: " + string.Join(" ", check.Reasons));
            }
            else if (check.Outcome == CreditCheckOutcome.Warning)
            {
                warnings.AddRange(check.Reasons);
            }
        }

        var final = await store.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        await reservations.SyncAsync(final, settings, today, removed, cancellationToken).ConfigureAwait(false);
        await OrderEvents.ModifiedAsync(outbox, context, final, "Revision", cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Order", request.Id, new { request.Reason, final.Header.Revision, final.Header.NetAmountRon, Removed = removed.Count });
        return new SalesOrderConfirmation(final.Header.Id, final.Header.Number, final.Header.Status, final.Header.Revision, final.Header.RowVersion, creditHold,
            final.Header.AdvanceHold, warnings);
    }
}

/// <summary>Inchiderea restului liniilor (V3 4.8): rezervarea lor se elibereaza; fara rest deschis, comanda se inchide (ComandaVanzareInchisa).</summary>
internal sealed class CloseSalesOrderLinesHandler(ISalesOrderStore store, OrderReservations reservations, IOutbox outbox, ICurrentContext context, IAuditScope audit,
    TimeProvider time) : ICommandHandler<CloseSalesOrderLines, SalesOrderState>
{
    public async Task<SalesOrderState> Handle(CloseSalesOrderLines request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var before = await store.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        var state = await store.CloseLinesAsync(companyId, request.Id, request.LineIds, request.ReasonId, request.RowVersion, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        var order = await store.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        var settings = await store.LoadSettingsAsync(companyId, before.Header.PartnerId, cancellationToken).ConfigureAwait(false);
        await reservations.SyncAsync(order, settings, today, [], cancellationToken).ConfigureAwait(false);
        if (state.Status == SalesOrderStatus.Closed)
        {
            await outbox.EnqueueAsync(new ComandaVanzareInchisa(request.Id, state.Number!, order.Header.ClosedAt ?? time.GetUtcNow().UtcDateTime)
                { CompanyId = companyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await OrderEvents.ModifiedAsync(outbox, context, order, "LinesClosed", cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Sales.Order", request.Id, new { Closed = request.LineIds ?? [], request.ReasonId, Status = state.Status.ToString() });
        return state;
    }
}

internal sealed class ReopenSalesOrderLineHandler(ISalesOrderStore store, OrderReservations reservations, IOutbox outbox, ICurrentContext context, IAuditScope audit,
    TimeProvider time) : ICommandHandler<ReopenSalesOrderLine, SalesOrderState>
{
    public async Task<SalesOrderState> Handle(ReopenSalesOrderLine request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        _ = await store.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        var state = await store.ReopenLineAsync(companyId, request.Id, request.LineId, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        var order = await store.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        var settings = await store.LoadSettingsAsync(companyId, order.Header.PartnerId, cancellationToken).ConfigureAwait(false);
        await reservations.SyncAsync(order, settings, today, [], cancellationToken).ConfigureAwait(false);
        await OrderEvents.ModifiedAsync(outbox, context, order, "LineReopened", cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Order", request.Id, new { Reopened = request.LineId });
        return state;
    }
}

/// <summary>Anularea (V3 4.8): ciorna libera; comanda confirmata doar fara documente in aval (52216). Rezervarile si legaturile cu oferta se elibereaza.</summary>
internal sealed class CancelSalesOrderHandler(ISalesOrderStore store, OrderReservations reservations, IDocumentLinkService links, IOutbox outbox,
    ICurrentContext context, IAuditScope audit, TimeProvider time) : ICommandHandler<CancelSalesOrder, SalesOrderState>
{
    public async Task<SalesOrderState> Handle(CancelSalesOrder request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var order = await store.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        if (order.Header.Status == SalesOrderStatus.Confirmed)
        {
            try
            {
                await links.EnsureSourceFreeAsync(OrderErrors.Ref(request.Id), null, cancellationToken).ConfigureAwait(false);
            }
            catch (ErpException ex) when (ex.Code == "CORE_SOURCE_LINE_LOCKED")
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_ORDER_HAS_DOWNSTREAM",
                    "Comanda are documente generate din ea (dispoziții, avize, facturi); stornați-le întâi sau închideți restul liniilor.");
            }
        }

        var state = await store.CancelAsync(companyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        await reservations.ReleaseAllAsync(order, ReleaseReason.LineCancelled, cancellationToken).ConfigureAwait(false);
        if (order.Header.SourceQuoteId is not null)
        {
            await links.DeactivateAsync(OrderErrors.Ref(request.Id), cancellationToken).ConfigureAwait(false);
        }

        if (order.Header.Number is not null)
        {
            var reason = await store.ReasonCodeAsync(companyId, request.ReasonId, cancellationToken).ConfigureAwait(false) ?? string.Empty;
            await outbox.EnqueueAsync(new ComandaVanzareAnulata(request.Id, order.Header.Number, [.. order.Lines.Select(l => l.Id)], reason)
                { CompanyId = companyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Sales.Order", request.Id, new { Cancelled = true, request.ReasonId, request.Note });
        return state;
    }
}

/// <summary>Jobul de orizont (V3 3.9): livrarile comenzilor confirmate intrate in orizont se rezerva ferm si se marcheaza.</summary>
internal sealed class ReserveHorizonHandler(ISalesOrderStore store, OrderReservations reservations, ICurrentContext context)
    : ICommandHandler<ReserveHorizon, int>
{
    public async Task<int> Handle(ReserveHorizon request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var settings = await store.LoadSettingsAsync(companyId, 0, cancellationToken).ConfigureAwait(false);
        if (!settings.ReserveOnConfirm)
        {
            return 0;
        }

        var until = request.Today.AddDays(settings.ReservationHorizonDays);
        var count = 0;
        foreach (var id in await store.HorizonCandidatesAsync(companyId, until, cancellationToken).ConfigureAwait(false))
        {
            var order = await store.GetAsync(companyId, id, context.UserId, request.Today, cancellationToken).ConfigureAwait(false);
            if (order is null || order.Header.Status != SalesOrderStatus.Confirmed)
            {
                continue;
            }

            await reservations.SyncAsync(order, settings, request.Today, [], cancellationToken).ConfigureAwait(false);
            var flags = order.Lines.Where(l => l.Kind == QuoteLineKind.Item && l.IsStockable)
                .SelectMany(l => l.Schedules.Where(s => !s.IsInReservationHorizon && s.RequestedDate <= until)
                    .Select(s => new OrderSchedulePromise(s.Id, s.PromisedDate, s.IsPromiseManual, s.PromiseRiskDate, true)))
                .ToList();
            await store.SetPromisesAsync(companyId, id, flags, cancellationToken).ConfigureAwait(false);
            count++;
        }

        return count;
    }
}

internal sealed class RecheckCreditHoldsHandler(CreditHoldRechecker rechecker, IAuditScope audit) : ICommandHandler<RecheckCreditHolds, int>
{
    public async Task<int> Handle(RecheckCreditHolds request, CancellationToken cancellationToken)
    {
        var lifted = await rechecker.RecheckAsync(request.PartnerId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Customer", request.PartnerId, new { CreditHoldsLifted = lifted });
        return lifted;
    }
}

internal sealed class GetSalesOrdersHandler(ISalesOrderStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetSalesOrders, IReadOnlyList<SalesOrderRow>>
{
    public Task<IReadOnlyList<SalesOrderRow>> Handle(GetSalesOrders request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request, context.UserId, SalesDays.Today(time), cancellationToken);
}

internal sealed class GetSalesOrderHandler(ISalesOrderStore store, ICurrentContext context, TimeProvider time) : IQueryHandler<GetSalesOrder, SalesOrderDetail>
{
    public async Task<SalesOrderDetail> Handle(GetSalesOrder request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
}

internal sealed class GetSalesOrderRevisionsHandler(ISalesOrderStore store, ICurrentContext context)
    : IQueryHandler<GetSalesOrderRevisions, IReadOnlyList<SalesRevisionRow>>
{
    public Task<IReadOnlyList<SalesRevisionRow>> Handle(GetSalesOrderRevisions request, CancellationToken cancellationToken) =>
        store.ListRevisionsAsync(context.CompanyId, request.Id, cancellationToken);
}

internal sealed class GetSalesOrderRevisionSnapshotHandler(ISalesOrderStore store, ICurrentContext context) : IQueryHandler<GetSalesOrderRevisionSnapshot, string>
{
    public async Task<string> Handle(GetSalesOrderRevisionSnapshot request, CancellationToken cancellationToken) =>
        await store.GetRevisionSnapshotAsync(context.CompanyId, request.Id, request.Revision, cancellationToken).ConfigureAwait(false)
        ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Revizia nu există.");
}
