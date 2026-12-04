using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Sales.Application.DeliveryOrders;
using Erp.Sales.Application.ETransport;
using Erp.Sales.Application.Orders;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.DeliveryNotes;

internal sealed class GetDeliveryNotesHandler(IDeliveryNoteStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetDeliveryNotes, IReadOnlyList<SalesDeliveryNoteRow>>
{
    public Task<IReadOnlyList<SalesDeliveryNoteRow>> Handle(GetDeliveryNotes request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request, context.UserId, SalesDays.Today(time), cancellationToken);
}

internal sealed class GetDeliveryNoteHandler(IDeliveryNoteStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetDeliveryNote, SalesDeliveryNoteDetail>
{
    public async Task<SalesDeliveryNoteDetail> Handle(GetDeliveryNote request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
        ?? throw DeliveryNoteErrors.NotFound();
}

internal sealed class GenerateDeliveryNoteHandler(IDeliveryNoteStore store, DeliveryNoteBuilder builder, ITransactionTypeService transactions,
    IDocumentLinkService links, ICurrentContext context, IAuditScope audit, TimeProvider time) : ICommandHandler<GenerateDeliveryNote, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(GenerateDeliveryNote request, CancellationToken cancellationToken)
    {
        var picks = request.Picks.GroupBy(p => p.SourceLineId!.Value).Select(g => (LineId: g.Key, Qty: g.Sum(p => p.Qty ?? 0m))).ToList();
        var rows = await builder.OrderLinesAsync(picks.Select(p => p.LineId), cancellationToken).ConfigureAwait(false);
        if (rows.Count == 0)
        {
            throw SalesErrors.InvalidReference("Liniile alese nu sunt linii de articol ale comenzilor firmei.");
        }

        var first = rows[0];
        var transaction = await transactions.GetAsync(request.TransactionTypeId, cancellationToken).ConfigureAwait(false);
        var input = new SaveDeliveryNote(null, transaction.Id, request.DocDate ?? SalesDays.Today(time), first.PartnerId, first.DeliveryPointId, null, null, null,
            null, null, null, null, null, null, null, null, null, null, true, null,
            [.. picks.Select(p => new SalesDeliveryNoteLineInput(p.LineId, rows.FirstOrDefault(r => r.LineId == p.LineId)?.ItemVariantId ?? 0, null, p.Qty, null,
                null, null, null))], null);
        var (save, sourceRows) = await builder.BuildAsync(input, transaction, cancellationToken).ConfigureAwait(false);
        var written = await store.SaveAsync(context.CompanyId, save, context.UserId, cancellationToken).ConfigureAwait(false);
        await links.ConsumeAsync(context.CompanyId, DeliveryNoteErrors.Ref(written.Id), transaction.Id,
            DeliveryNoteBuilder.Links(save.Lines, written.LineIds, sourceRows), LinkState.Draft, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DeliveryNote", written.Id, new { Generated = true, save.PartnerId, Lines = save.Lines.Count, save.TotalAmountRon });
        return new SalesDocumentSaved(written.Id, written.RowVersion, []);
    }
}

internal sealed class SaveDeliveryNoteHandler(IDeliveryNoteStore store, DeliveryNoteBuilder builder, ITransactionTypeService transactions,
    IDocumentLinkService links, ICurrentContext context, IAuditScope audit, TimeProvider time) : ICommandHandler<SaveDeliveryNote, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(SaveDeliveryNote request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var existing = request.Id is { } id
            ? await store.GetAsync(companyId, id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
                ?? throw DeliveryNoteErrors.NotFound()
            : null;
        if (existing is not null && (existing.Header.Status != SalesDeliveryNoteStatus.Draft || existing.Header.IsReversal))
        {
            throw DeliveryNoteErrors.Locked();
        }

        if (existing?.Header.DeliveryOrderId is not null)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_DO_LOCKED",
                "Avizul din dispoziție preia cantitățile și loturile pregătite; ștergeți-l și generați-l din nou sau schimbați doar datele de transport.");
        }

        TransactionTypeDto transaction;
        if (existing is not null)
        {
            transaction = await transactions.GetAsync(existing.Header.TransactionTypeId, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var behavior = request.ConsignmentWarehouseId is not null
                ? DeliveryNoteBuilder.ConsignmentBehavior
                : request.Lines.Any(l => l.SalesOrderLineId is not null) ? DeliveryNoteBuilder.FromOrderBehavior : DeliveryNoteBuilder.ManualBehavior;
            var visible = (await transactions.ListForUserAsync(companyId, SalesDocumentTypes.DeliveryNote, cancellationToken).ConfigureAwait(false))
                .Where(t => t.Behavior is DeliveryNoteBuilder.ManualBehavior or DeliveryNoteBuilder.FromOrderBehavior or DeliveryNoteBuilder.ConsignmentBehavior)
                .ToList();
            transaction = (request.TransactionTypeId is { } chosen
                    ? visible.FirstOrDefault(t => t.Id == chosen)
                    : visible.Where(t => t.Behavior == behavior).OrderByDescending(t => t.IsDefault).FirstOrDefault())
                ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_NO_ACTIVE_TRANSACTION", "Nu aveți o tranzacție activă pentru acest tip de aviz.");
        }

        var (save, rows) = await builder.BuildAsync(request, transaction, cancellationToken).ConfigureAwait(false);
        var written = await store.SaveAsync(companyId, save, context.UserId, cancellationToken).ConfigureAwait(false);
        var dest = DeliveryNoteErrors.Ref(written.Id);
        var requests = DeliveryNoteBuilder.Links(save.Lines, written.LineIds, rows);
        if (requests.Count > 0)
        {
            await links.ConsumeAsync(companyId, dest, transaction.Id, requests, LinkState.Draft, cancellationToken).ConfigureAwait(false);
        }
        else if (existing is not null)
        {
            await links.DeactivateAsync(dest, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Sales.DeliveryNote", written.Id, new { save.PartnerId, Lines = save.Lines.Count, save.TotalAmountRon });
        return new SalesDocumentSaved(written.Id, written.RowVersion, []);
    }
}

internal sealed class DeleteDeliveryNoteHandler(IDeliveryNoteStore store, IDocumentLinkService links, ICurrentContext context, IAuditScope audit,
    TimeProvider time) : ICommandHandler<DeleteDeliveryNote, bool>
{
    public async Task<bool> Handle(DeleteDeliveryNote request, CancellationToken cancellationToken)
    {
        var note = await store.GetAsync(context.CompanyId, request.Id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
            ?? throw DeliveryNoteErrors.NotFound();
        if (note.Header.Status != SalesDeliveryNoteStatus.Draft)
        {
            throw DeliveryNoteErrors.Locked();
        }

        await links.DeactivateAsync(DeliveryNoteErrors.Ref(request.Id), cancellationToken).ConfigureAwait(false);
        await store.DeleteAsync(context.CompanyId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DeliveryNote", request.Id, new { Deleted = true });
        return true;
    }
}

internal sealed class ValidateDeliveryNoteHandler(IDeliveryNoteStore store, DeliveryNoteBuilder builder, ICustomerTermsProvider terms, ICreditCheck credit,
    INumberSeriesService numbers, IStockLedger ledger, IDocumentLinkService links, IPeriodLock periods, IWarehouseLookup warehouses, DeliveryOrderSync orders,
    DeliveryReversals reversals, DeliveryOrderClosing deliveryOrders, DeliveryAutoClose autoClose, ETransportService etransport, IETransportStore etransportStore,
    IOutbox outbox, ICurrentContext context, IAuditScope audit, TimeProvider time) : ICommandHandler<ValidateDeliveryNote, DeliveryNoteState>
{
    private const string MovementType = "ISSUE_SALE";

    public async Task<DeliveryNoteState> Handle(ValidateDeliveryNote request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var detail = await store.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false)
            ?? throw DeliveryNoteErrors.NotFound();
        var h = detail.Header;
        if (h.Status != SalesDeliveryNoteStatus.Draft)
        {
            throw DeliveryNoteErrors.Locked();
        }

        // Stornarea in ciorna a refuzului: marfa a ajuns inapoi (V4 3.8).
        if (h.IsReversal)
        {
            var reversed = await reversals.ValidateDraftAsync(detail, request.RowVersion, cancellationToken).ConfigureAwait(false);
            audit.Describe("Sales.DeliveryNote", h.ReversalOfId!.Value, new { Reversal = h.Id, reversed.Number, h.ReasonId });
            return reversed;
        }

        var warehouse = await warehouses.GetAsync(h.WarehouseId, cancellationToken).ConfigureAwait(false);
        if (warehouse is null || warehouse.CompanyId != companyId || !warehouse.IsActive)
        {
            throw SalesErrors.InvalidReference("Gestiunea avizului nu există în firmă sau este inactivă.");
        }

        // Gestiunea cu depozit organizat livreaza doar prin dispozitie (V4 decizia 1).
        if (warehouse.DeliveryOrderMode == 2 && h.Behavior is DeliveryNoteBuilder.ManualBehavior or DeliveryNoteBuilder.FromOrderBehavior)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_DO_REQUIRED",
                $"Gestiunea {warehouse.Code} livrează doar prin dispoziție de livrare; generați avizul din dispoziție.");
        }

        if (h.IsConsignment)
        {
            await builder.EnsureConsignmentWarehouseAsync(h.ConsignmentWarehouseId, h.PartnerId, h.WarehouseId, cancellationToken).ConfigureAwait(false);
        }

        if (await periods.IsClosedAsync(companyId, h.DocDate, cancellationToken).ConfigureAwait(false))
        {
            throw ErpException.Conflict(CoreErrorCodes.PeriodClosed, $"Luna datei {h.DocDate:dd.MM.yyyy} este închisă.");
        }

        var effective = await terms.GetEffectiveAsync(companyId, h.PartnerId, cancellationToken).ConfigureAwait(false);
        if (effective.IsBlocked)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_CUSTOMER_BLOCKED", $"Clientul este blocat: {effective.BlockReason}.");
        }

        if (effective.RequiresCustomerItemCodes && detail.Lines.FirstOrDefault(l => string.IsNullOrWhiteSpace(l.CustomerItemCode)) is { } noCode)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_CUSTOMER_ITEM_CODE_MISSING",
                $"Linia {noCode.LineNo} ({noCode.VariantCode}) nu are codul articolului la client, cerut de client.");
        }

        var rows = await builder.OrderLinesAsync(detail.Lines.Where(l => l.SalesOrderLineId is not null).Select(l => l.SalesOrderLineId!.Value),
            cancellationToken).ConfigureAwait(false);
        foreach (var row in rows)
        {
            DeliveryNoteBuilder.EnsureDeliverable(row);
        }

        if (h.DeliveryOrderId is { } deliveryOrderId)
        {
            await deliveryOrders.EnsureDeliverableAsync(deliveryOrderId, detail, cancellationToken).ConfigureAwait(false);
        }

        // Creditul la livrare (V1 4.3): valoarea avizului din comanda e deja in expunere (comanda deschisa), deci nu se dubleaza. Consignatia nu e vanzare.
        var warnings = new List<string>();
        if (!h.IsConsignment)
        {
            var check = await credit.CheckAsync(companyId, new CreditCheckRequest(h.PartnerId, CreditCheckPoint.Delivery, h.TotalAmountRon, rows.Count > 0,
                SalesDocumentTypes.DeliveryNote, h.Id, true), cancellationToken).ConfigureAwait(false);
            if (check.Outcome == CreditCheckOutcome.Hold)
            {
                throw new ErpException(ErpErrorKind.Conflict, check.ErrorCode ?? "SALES_CREDIT_LIMIT_EXCEEDED",
                    check.Reasons.Count > 0 ? string.Join(" ", check.Reasons) : "Livrarea depășește creditul clientului.");
            }

            if (check.Outcome == CreditCheckOutcome.Warning)
            {
                warnings.AddRange(check.Reasons);
            }
        }

        var lots = await LotsAsync(detail, cancellationToken).ConfigureAwait(false);
        var number = (await numbers.NextAsync(companyId, SalesDocumentTypes.DeliveryNote, h.DocDate, cancellationToken,
            choice: new NumberSeriesChoice(UserId: context.UserId)).ConfigureAwait(false)).Formatted;
        var lotRows = await store.ValidateAsync(companyId, h.Id, number, lots, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);

        // Iesirea din stoc (S2, S3): ISSUE_SALE pe fiecare rand de lot, cu consumul rezervarii (alegerea dispozitiei sau linia comenzii, S5 3.2); la
        // consignatie, transferul in gestiunea clientului (TRANSFER_OUT / TRANSFER_IN, la cost, V4 3.10).
        var lines = detail.Lines.ToDictionary(l => l.Id);
        var movements = new List<DeliveryMovement>();
        var stockRows = lotRows.Where(r => lines[r.LineId].IsStockable).ToList();
        if (ledger.IsEnabled && stockRows.Count > 0)
        {
            var requests = new List<StockMovementRequest>();
            foreach (var r in stockRows)
            {
                var line = lines[r.LineId];
                if (h.ConsignmentWarehouseId is { } consignment)
                {
                    requests.Add(new StockMovementRequest(r.Id, 1, "TRANSFER_OUT", h.DepotId, h.WarehouseId, line.ItemVariantId, -r.QtyBase, null, r.LotId, null,
                        null, r.SerialId, null, null, null) { ConsumesReservationOfSourceLineId = line.SalesOrderLineId });
                    requests.Add(new StockMovementRequest(r.Id, 2, "TRANSFER_IN", null, consignment, line.ItemVariantId, r.QtyBase, null, r.LotId, null, null,
                        r.SerialId, null, null, null));
                }
                else
                {
                    requests.Add(new StockMovementRequest(r.Id, 1, MovementType, h.DepotId, h.WarehouseId, line.ItemVariantId, -r.QtyBase, null, r.LotId, null,
                        null, r.SerialId, null, null, null)
                    {
                        ConsumesReservationOfSourceLineId = r.DeliveryOrderPickId is { } pickId ? PickReservations.KeyOf(pickId) : line.SalesOrderLineId,
                    });
                }
            }

            var posted = await ledger.PostAsync(new StockPostingRequest(companyId, SalesDocumentTypes.Module, SalesDocumentTypes.DeliveryNote, h.Id, number,
                h.DocDate, h.DocDate, h.PartnerId, false, requests), cancellationToken).ConfigureAwait(false);
            movements.AddRange(posted.Movements.Where(m => m.QtyBase < 0m)
                .Select(m => new DeliveryMovement(m.SourceLineId, m.MovementId, Math.Abs(m.CostAmount))));
        }

        var rowVersion = await store.SetMovementsAsync(companyId, h.Id, movements, cancellationToken).ConfigureAwait(false);
        await links.ActivateAsync(DeliveryNoteErrors.Ref(h.Id), cancellationToken).ConfigureAwait(false);
        var closed = await autoClose.CloseSmallRestsAsync(rows.Select(r => r.LineId), cancellationToken).ConfigureAwait(false);
        await orders.SyncAsync(rows.Select(r => r.SalesOrderId), today, cancellationToken).ConfigureAwait(false);
        if (h.DeliveryOrderId is { } orderId)
        {
            await deliveryOrders.CloseIfDeliveredAsync(orderId, cancellationToken).ConfigureAwait(false);
        }

        // e-Transport (V4 3.7): regulile pe aviz sau pe incarcatura planului; declaratia necesara se trimite daca integrarea e instalata.
        var validated = await store.GetAsync(companyId, h.Id, 0, today, cancellationToken).ConfigureAwait(false) ?? throw DeliveryNoteErrors.NotFound();
        var load = h.DeliveryPlanId is { } planId ? await etransportStore.GetPlanGoodsAsync(companyId, planId, cancellationToken).ConfigureAwait(false) : null;
        var etStatus = await etransport.EvaluateAsync(validated, h.DispatchAt is { } at ? DateOnly.FromDateTime(at) : h.DocDate, load, true, cancellationToken)
            .ConfigureAwait(false);
        if (etStatus == ETransportService.Needed)
        {
            warnings.Add($"Avizul {number} cere cod UIT e-Transport înainte de plecare.");
        }

        validated = await store.GetAsync(companyId, h.Id, 0, today, cancellationToken).ConfigureAwait(false) ?? throw DeliveryNoteErrors.NotFound();
        await outbox.EnqueueAsync(DeliveryNoteEvents.Delivered(validated, companyId, context.CorrelationId), cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DeliveryNote", h.Id, new
        {
            Number = number, h.TotalAmountRon, validated.Header.CostAmountRon, Movements = movements.Count, ClosedOrderLines = closed, ETransport = etStatus,
        });
        return new DeliveryNoteState(h.Id, number, SalesDeliveryNoteStatus.Validated, validated.Header.RowVersion, warnings);
    }

    /// <summary>
    /// Loturile finale: cele alese in ciorna (sau pregatite pe dispozitie) raman; liniile stocabile fara lot primesc propunerea FEFO a Stocurilor (S4), cu durata
    /// minima a clientului si fara rezervarea propriei linii de comanda; ce nu acopera propunerea (sau articolul fara lot) ramane un rand fara lot.
    /// </summary>
    private async Task<IReadOnlyList<DeliveryLotWrite>> LotsAsync(SalesDeliveryNoteDetail detail, CancellationToken ct)
    {
        var h = detail.Header;
        var result = new List<DeliveryLotWrite>();
        foreach (var line in detail.Lines)
        {
            var chosen = detail.Lots.Where(t => t.LineId == line.Id).ToList();
            if (chosen.Count > 0)
            {
                result.AddRange(chosen.Select(t => new DeliveryLotWrite(line.Id, t.LotId, t.SerialId, t.LotCode, t.ExpiryDate, t.QtyBase, t.DeliveryOrderPickId)));
                continue;
            }

            var left = line.QtyBase;
            if (line.IsStockable && ledger.IsEnabled)
            {
                var proposal = await ledger.ProposeLotsAsync(new LotProposalRequest(context.CompanyId, h.WarehouseId, h.DepotId, line.ItemVariantId, line.QtyBase,
                    h.PartnerId, h.DocDate, line.SalesOrderLineId), ct).ConfigureAwait(false);
                foreach (var lot in proposal)
                {
                    var take = Math.Min(lot.QtyBase, left);
                    if (take <= 0m)
                    {
                        break;
                    }

                    result.Add(new DeliveryLotWrite(line.Id, lot.LotId, null, lot.LotCode, lot.ExpiryDate, take));
                    left -= take;
                }
            }

            if (left > 0m)
            {
                result.Add(new DeliveryLotWrite(line.Id, null, null, null, null, left));
            }
        }

        return result;
    }
}
