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

    /// <summary>
    /// Data de risc a livrarilor deschise ale unei comenzi confirmate (V3 3.9, regula 7; V3.5): acoperirea se recalculeaza din proiectatul de azi, cu
    /// partea proprie a liniei adaugata (comanda e deja in cerere), iar data promisa ramane cea trimisa clientului. Intoarce livrarile cu data de risc
    /// schimbata (gol daca nimic nu s-a schimbat).
    /// </summary>
    public async Task<IReadOnlyList<OrderSchedulePromise>> RiskAsync(SalesOrderDetail order, OrderSettings settings, DateOnly today, CancellationToken ct)
    {
        var changed = new List<OrderSchedulePromise>();
        var beyond = PromiseRisk.Beyond(today, settings.PromiseHorizonDays);
        foreach (var line in order.Lines.Where(l => l.Kind == QuoteLineKind.Item && l.Schedules.Count > 0))
        {
            IReadOnlyList<DateOnly?>? computed = null;
            if (line.OpenQtyBase > 0 && line.IsStockable && ledger.IsEnabled)
            {
                var warehouseId = line.WarehouseId ?? order.Header.WarehouseId;
                var projected = await ledger.GetProjectedAvailabilityAsync(context.CompanyId, null, warehouseId, line.ItemVariantId!.Value, today,
                    settings.PromiseHorizonDays, ct).ConfigureAwait(false);
                if (projected.Count > 0)
                {
                    computed = PromiseCalculator.Calculate(projected, line.OpenQtyBase, [.. line.Schedules.Select(s => (s.RequestedDate, s.QtyBase))],
                        settings.PickLeadDays, today);
                }
            }

            for (var i = 0; i < line.Schedules.Count; i++)
            {
                var s = line.Schedules[i];
                var risk = computed is null ? null : PromiseRisk.Of(s.PromisedDate ?? s.RequestedDate, computed[i], beyond);
                if (risk != s.PromiseRiskDate)
                {
                    changed.Add(new OrderSchedulePromise(s.Id, s.PromisedDate, s.IsPromiseManual, risk, s.IsInReservationHorizon));
                }
            }
        }

        return changed;
    }
}

/// <summary>Data de risc a unei livrari (V3 3.9, regula 7): acoperirea calculata azi, daca e dupa data promisa; fara acoperire in orizont, ziua de dupa orizont.</summary>
public static class PromiseRisk
{
    public static DateOnly Beyond(DateOnly today, short promiseHorizonDays) => today.AddDays(promiseHorizonDays + 1);

    public static DateOnly? Of(DateOnly promised, DateOnly? calculated, DateOnly beyond) => calculated switch
    {
        null => beyond,
        { } c when c > promised => c,
        _ => null,
    };
}

/// <summary>
/// Recalcularea datei de risc a unei comenzi (V3.5): la jobul zilnic si la evenimentele de rezervare ale Stocurilor (RezervareNeacoperita, RezervareAlocata,
/// RezervareModificata cu cantitate in asteptare). Doar comenzile confirmate; data promisa nu se schimba (alerta, nu o data noua trimisa clientului).
/// </summary>
public sealed class OrderRisk(ISalesOrderStore store, OrderPromises promises, ICurrentContext context)
{
    public async Task<bool> RecalculateAsync(long orderId, DateOnly today, CancellationToken ct)
    {
        var order = await store.GetAsync(context.CompanyId, orderId, context.UserId, today, ct).ConfigureAwait(false);
        if (order is null || order.Header.Status != SalesOrderStatus.Confirmed)
        {
            return false;
        }

        var settings = await store.LoadSettingsAsync(context.CompanyId, order.Header.PartnerId, ct, orderId).ConfigureAwait(false);
        var changed = await promises.RiskAsync(order, settings, today, ct).ConfigureAwait(false);
        if (changed.Count > 0)
        {
            await store.SetPromisesAsync(context.CompanyId, orderId, changed, ct).ConfigureAwait(false);
        }

        return changed.Count > 0;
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
            // Blocajul = cererea scadenta in orizont minus livrarea neta, cel mult restul deschis (V4 3.3), fara ce e in pregatire pe dispozitii (rezervat
            // specific pe loturi, V4 3.1). Stocurile tin rezervarea ca total pe linie, inclusiv partea consumata de avize (consumul nu revine la stornare),
            // deci totalul cerut = livrat brut (validat + stornat) + blocajul.
            var due = line.Schedules.Where(s => s.RequestedDate <= horizonEnd).ToList();
            var qty = Math.Min(Math.Max(0m, due.Sum(s => s.QtyBase) - line.DeliveredQtyBase - line.PreparingQtyBase),
                line.OpenQtyBase - line.PreparingQtyBase);
            if (h.Status != SalesOrderStatus.Confirmed || !settings.ReserveOnConfirm || !line.IsStockable || qty <= 0)
            {
                await ledger.ReleaseAsync(context.CompanyId, SalesDocumentTypes.Module, line.Id,
                    line.ClosedQtyBase > 0 ? ReleaseReason.Manual : ReleaseReason.LineCancelled, ct).ConfigureAwait(false);
                continue;
            }

            var last = due.Max(s => s.RequestedDate);
            ReservationRequest Request(decimal total) => new(context.CompanyId, SalesDocumentTypes.Module, SalesDocumentTypes.Order, h.Id, line.Id, null,
                line.WarehouseId ?? h.WarehouseId, line.ItemVariantId!.Value, null, null, total, ReservationKind.Firm, h.PartnerId, due.Min(s => s.RequestedDate),
                h.ReservationPriority, last.AddDays(settings.ReservationExpiryDays + 1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), AllowWaiting: true);
            var total = line.DeliveredQtyBase + line.ReversedQtyBase + qty;
            var result = await ledger.ReserveAsync(Request(total), ct).ConfigureAwait(false);
            var open = result.QtyReserved + result.QtyWaiting;
            if (open != qty)
            {
                // Consumul real difera de livrarea bruta (rezervare noua dupa una consumata integral, consum plafonat): se corecteaza la blocajul exact.
                await ledger.ReserveAsync(Request(Math.Max(qty, total - open + qty)), ct).ConfigureAwait(false);
            }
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
        rowVersion = await builder.WritePricingAsync(build, orderId, cancellationToken).ConfigureAwait(false) ?? rowVersion;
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
        var lines = new List<SalesOrderLineInput>();
        foreach (var l in quote.Lines.OrderBy(l => l.LineNo))
        {
            if (l.Kind == QuoteLineKind.Text)
            {
                lines.Add(new SalesOrderLineInput(null, QuoteLineKind.Text, null, null, null, l.Description, null, 0m, null, null, null, null));
                continue;
            }

            var included = accepted ? l.IsAccepted == true : l.IsPrincipal && !l.IsOptional;
            if (!included)
            {
                continue;
            }

            var qty = accepted && l.AcceptedQty is { } a ? a : l.Qty!.Value;
            IReadOnlyList<SalesOrderScheduleInput>? schedules = l.Schedules.Count > 0 && l.Schedules.Sum(s => s.Qty) == qty
                ? [.. l.Schedules.Select(s => new SalesOrderScheduleInput(s.RequestedDate < today ? today : s.RequestedDate, s.Qty))]
                : null;
            lines.Add(new SalesOrderLineInput(null, QuoteLineKind.Item, l.ItemVariantId, l.UomId, qty, l.Description, l.UnitPrice, l.ManualDiscountPct, null, null, l.Id,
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
        rowVersion = await builder.WritePricingAsync(build, orderId, cancellationToken).ConfigureAwait(false) ?? rowVersion;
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

/// <summary>Confirmarea comenzii (V3 3.5, 4.4): pipeline-ul din OrderConfirmer; cu aprobare pe valoare ceruta, comanda trece in De aprobat.</summary>
internal sealed class ConfirmSalesOrderHandler(OrderConfirmer confirmer) : ICommandHandler<ConfirmSalesOrder, SalesOrderConfirmation>
{
    public Task<SalesOrderConfirmation> Handle(ConfirmSalesOrder request, CancellationToken cancellationToken) =>
        confirmer.ConfirmAsync(request.Id, request.RowVersion, false, cancellationToken);
}

/// <summary>Revizia comenzii confirmate (V3 3.7, 4.7).</summary>
internal sealed class ReviseSalesOrderHandler(ISalesOrderStore store, OrderBuilder builder, OrderPromises promises, OrderReservations reservations,
    IDocumentLinkService links, ICreditCheck credit, Approvals.ApprovalPlanner approvals, Approvals.ISalesApprovalStore approvalStore, IOutbox outbox,
    ICurrentContext context, IAuditScope audit, TimeProvider time, IDocumentPricingStore? pricing = null)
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
        await builder.WritePricingAsync(build, request.Id, cancellationToken).ConfigureAwait(false);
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
                state = await store.SetCreditHoldAsync(companyId, request.Id, true, OrderConfirmer.HoldReason(check.Exposure), context.UserId, cancellationToken)
                    .ConfigureAwait(false);
                creditHold = true;
                warnings.Add("Comanda revizuită rămâne oprită pentru credit: " + string.Join(" ", check.Reasons));
            }
            else if (check.Outcome == CreditCheckOutcome.Warning)
            {
                warnings.AddRange(check.Reasons);
            }
        }

        // Aprobarea pe valoare (V3 3.8): peste valoarea aprobata plus toleranta, daca autorul nu si-o acopera, comanda ramane confirmata dar oprita
        // (ApprovalHold) pana la aprobare; rezervarile raman.
        var (valueNeed, plan) = await approvals.PlanAsync(SalesDocumentType.SalesOrder, p.PartnerId, revised.Header.PaymentTermDays, revised.Header.NetAmountRon,
            cancellationToken).ConfigureAwait(false);
        var need = plan.OrderValueApproval && valueNeed is not null
            && Approvals.ApprovalPlanner.OverTolerance(revised.Header.NetAmountRon, p.ApprovedNetAmountRon, plan.ReapprovalTolerancePct)
            ? valueNeed
            : null;

        // Exceptiile de pret ale reviziei (V2 3.9): blocarile resping revizia; cele peste ce s-a aprobat deja cer din nou aprobare.
        var priceApproval = false;
        if (pricing is not null && await pricing.GetAsync(companyId, SalesDocumentType.SalesOrder, request.Id, cancellationToken).ConfigureAwait(false) is { } px)
        {
            switch (px.State.PriceBlockKind)
            {
                case 3:
                    throw new ErpException(ErpErrorKind.Conflict, "SALES_PRICE_BELOW_MARGIN", "Marja unei linii este sub minimul firmei, iar politica de preț o blochează.");
                case 4:
                    throw new ErpException(ErpErrorKind.Conflict, "SALES_PRICE_BELOW_COST", "Prețul unei linii este sub cost, iar politica de preț îl blochează.");
                case 5:
                    throw new ErpException(ErpErrorKind.Conflict, "SALES_PRICE_MISSING", "Prețul unei linii este sub prețul minim al listei.");
                default:
                    break;
            }

            if (px.State.PriceApprovalLevel is { } level)
            {
                if (px.State.PxBelowCost && !px.State.ApprovedBelowCost && px.State.PriceReasonId is null)
                {
                    throw new ErpException(ErpErrorKind.Conflict, "SALES_PRICE_BELOW_COST", "Prețul sub cost se trimite la aprobare doar cu un motiv al excepției.");
                }

                priceApproval = true;
                if (level > (need?.Level ?? 0))
                {
                    need = new Approvals.ApprovalNeed(level, need?.ExtraDays ?? 0);
                }
            }
        }

        if (need is not null)
        {
            await approvalStore.RequestAsync(companyId, SalesDocumentType.SalesOrder, request.Id, need, context.UserId, cancellationToken).ConfigureAwait(false);
            warnings.Add(priceApproval
                ? $"Excepțiile de preț ale reviziei cer aprobarea de nivel {need.Level} înainte de livrare."
                : $"Valoarea revizuită depășește valoarea aprobată; comanda așteaptă aprobarea de nivel {need.Level} înainte de livrare.");
        }

        var final = await store.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        await reservations.SyncAsync(final, settings, today, removed, cancellationToken).ConfigureAwait(false);
        await OrderEvents.ModifiedAsync(outbox, context, final, final.Header.ApprovalHold ? "RevisionPendingApproval" : "Revision", cancellationToken)
            .ConfigureAwait(false);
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

/// <summary>
/// Anularea (V3 4.8): ciorna libera; comanda confirmata doar fara documente in aval (52216). Rezervarile si legaturile cu oferta se elibereaza; clientul
/// care a primit confirmarea pe email primeste instiintarea, iar proformele emise fara incasari se anuleaza (V3.3).
/// </summary>
internal sealed class CancelSalesOrderHandler(ISalesOrderStore store, OrderReservations reservations, IDocumentLinkService links, IOutbox outbox,
    OrderConfirmationSender sender, Proformas.ProformaService proformas, ICurrentContext context, IAuditScope audit, TimeProvider time) : ICommandHandler<CancelSalesOrder, SalesOrderState>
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

            // V3.3: clientul care a primit confirmarea afla de anulare; proformele emise si neincasate ale comenzii se anuleaza.
            await sender.NotifyCancelledAsync(order, string.IsNullOrWhiteSpace(request.Note) ? reason : request.Note, cancellationToken).ConfigureAwait(false);
            await proformas.CancelOpenForOrderAsync(request.Id, $"Comanda {order.Header.Number} a fost anulată.", cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Sales.Order", request.Id, new { Cancelled = true, request.ReasonId, request.Note });
        return state;
    }
}

/// <summary>Jobul de orizont (V3 3.9): livrarile comenzilor confirmate intrate in orizont se rezerva ferm si se marcheaza.</summary>
internal sealed class ReserveHorizonHandler(ISalesOrderStore store, OrderReservations reservations, OrderRisk risk, ICurrentContext context)
    : ICommandHandler<ReserveHorizon, int>
{
    public async Task<int> Handle(ReserveHorizon request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var settings = await store.LoadSettingsAsync(companyId, 0, cancellationToken).ConfigureAwait(false);
        var until = request.Today.AddDays(settings.ReservationHorizonDays);
        var count = 0;
        var horizon = settings.ReserveOnConfirm ? await store.HorizonCandidatesAsync(companyId, until, cancellationToken).ConfigureAwait(false) : [];
        foreach (var id in horizon)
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

        // V3.5: data de risc a tuturor comenzilor cu livrari deschise, din proiectatul de azi (alerta „in risc”, data promisa nu se schimba).
        foreach (var id in await store.OpenOrdersAsync(companyId, cancellationToken).ConfigureAwait(false))
        {
            if (await risk.RecalculateAsync(id, request.Today, cancellationToken).ConfigureAwait(false) && !horizon.Contains(id))
            {
                count++;
            }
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

internal sealed class GetSalesOrderCountersHandler(ISalesOrderStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetSalesOrderCounters, IReadOnlyList<ListCounter>>
{
    public Task<IReadOnlyList<ListCounter>> Handle(GetSalesOrderCounters request, CancellationToken cancellationToken) =>
        store.CountersAsync(context.CompanyId, context.UserId, SalesDays.Today(time), cancellationToken);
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

/// <summary>
/// Analiza datei promise a unei linii (macheta v3-06): proiectatul gestiunii fara cererea liniei (partea ei proprie se adauga inapoi la comanda confirmata),
/// acoperirea la data ceruta, data la care se acopera tot si impartirea propusa. Nu schimba comanda; impartirea se aplica prin revizie (sau salvarea ciornei).
/// </summary>
internal sealed class GetSalesOrderLinePromiseHandler(ISalesOrderStore store, IStockLedger ledger, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetSalesOrderLinePromise, SalesOrderLinePromiseDto>
{
    public async Task<SalesOrderLinePromiseDto> Handle(GetSalesOrderLinePromise request, CancellationToken cancellationToken)
    {
        var today = SalesDays.Today(time);
        var order = await store.GetAsync(context.CompanyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        var line = order.Lines.FirstOrDefault(l => l.Id == request.LineId && l.Kind == QuoteLineKind.Item)
            ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_ORDER_LINE_NOT_FOUND", "Linia de articol nu există pe comandă.");
        var settings = await store.LoadSettingsAsync(context.CompanyId, order.Header.PartnerId, cancellationToken, order.Header.Id).ConfigureAwait(false);
        var warehouseId = line.WarehouseId ?? order.Header.WarehouseId;
        var schedules = line.Schedules.Select(s => (s.RequestedDate, s.QtyBase)).ToList();
        IReadOnlyList<ProjectedAvailabilityDto> projected = line.IsStockable && ledger.IsEnabled && line.ItemVariantId is { } variant
            ? await ledger.GetProjectedAvailabilityAsync(context.CompanyId, null, warehouseId, variant, today, settings.PromiseHorizonDays, cancellationToken)
                .ConfigureAwait(false)
            : [];
        var own = order.Header.Status == SalesOrderStatus.Confirmed ? line.OpenQtyBase : 0m;
        var hasData = projected.Count > 0;
        var covered = hasData ? PromiseCalculator.Calculate(projected, own, schedules, settings.PickLeadDays, today) : schedules.Select(s => (DateOnly?)s.RequestedDate).ToList();
        var available = hasData ? PromiseCalculator.AvailableAtRequested(projected, own, schedules, settings.PickLeadDays, today) : schedules.Select(s => s.QtyBase).ToList();
        var result = line.Schedules.Select((s, i) =>
        {
            var factor = s.QtyBase == 0m ? 1m : s.Qty / s.QtyBase;
            // NET-14, exceptie: cantitatea disponibila a promisiunii e numai afisata (3 zecimale), nu se salveaza
            var availableQty = Math.Round(available[i] * factor, 3);
            return new SalesOrderSchedulePromiseDto(s.Id, s.Seq, s.RequestedDate, s.Qty, availableQty, Math.Max(0m, s.Qty - availableQty), covered[i], s.PromisedDate,
                s.PromiseRiskDate, [.. PromiseCalculator.Split(s.RequestedDate, s.Qty, s.QtyBase, available[i], covered[i]).Select(p => new PromiseSplitPart(p.Date, p.Qty))]);
        }).ToList();
        return new SalesOrderLinePromiseDto(line.Id, warehouseId, settings.PickLeadDays, settings.PromiseHorizonDays, hasData, result);
    }
}
