using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Sales.Application.Orders;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.DeliveryNotes;

internal sealed class GetDeliveryNotesHandler(IDeliveryNoteStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetDeliveryNotes, IReadOnlyList<DeliveryNoteRow>>
{
    public Task<IReadOnlyList<DeliveryNoteRow>> Handle(GetDeliveryNotes request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request, context.UserId, SalesDays.Today(time), cancellationToken);
}

internal sealed class GetDeliveryNoteHandler(IDeliveryNoteStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetDeliveryNote, DeliveryNoteDetail>
{
    public async Task<DeliveryNoteDetail> Handle(GetDeliveryNote request, CancellationToken cancellationToken) =>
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
            [.. picks.Select(p => new DeliveryNoteLineInput(p.LineId, rows.FirstOrDefault(r => r.LineId == p.LineId)?.ItemVariantId ?? 0, null, p.Qty, null,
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
        if (existing is not null && (existing.Header.Status != DeliveryNoteStatus.Draft || existing.Header.IsReversal))
        {
            throw DeliveryNoteErrors.Locked();
        }

        TransactionTypeDto transaction;
        if (existing is not null)
        {
            transaction = await transactions.GetAsync(existing.Header.TransactionTypeId, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var behavior = request.Lines.Any(l => l.SalesOrderLineId is not null) ? DeliveryNoteBuilder.FromOrderBehavior : DeliveryNoteBuilder.ManualBehavior;
            var visible = (await transactions.ListForUserAsync(companyId, SalesDocumentTypes.DeliveryNote, cancellationToken).ConfigureAwait(false))
                .Where(t => t.Behavior is DeliveryNoteBuilder.ManualBehavior or DeliveryNoteBuilder.FromOrderBehavior).ToList();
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
        if (note.Header.Status != DeliveryNoteStatus.Draft)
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
        if (h.Status != DeliveryNoteStatus.Draft)
        {
            throw DeliveryNoteErrors.Locked();
        }

        await SalesWarehouses.EnsureAsync(warehouses, h.WarehouseId, companyId, "Gestiunea avizului", cancellationToken).ConfigureAwait(false);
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

        // Creditul la livrare (V1 4.3): valoarea avizului din comanda e deja in expunere (comanda deschisa), deci nu se dubleaza.
        var warnings = new List<string>();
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

        var lots = await LotsAsync(detail, cancellationToken).ConfigureAwait(false);
        var number = (await numbers.NextAsync(companyId, SalesDocumentTypes.DeliveryNote, h.DocDate, cancellationToken,
            choice: new NumberSeriesChoice(UserId: context.UserId)).ConfigureAwait(false)).Formatted;
        var lotRows = await store.ValidateAsync(companyId, h.Id, number, lots, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);

        // Iesirea din stoc (S2, S3): o miscare ISSUE_SALE pe fiecare rand de lot, cu consumul rezervarii ferme a liniei comenzii (S5 3.2).
        var lines = detail.Lines.ToDictionary(l => l.Id);
        var movements = new List<DeliveryMovement>();
        var stockRows = lotRows.Where(r => lines[r.LineId].IsStockable).ToList();
        if (ledger.IsEnabled && stockRows.Count > 0)
        {
            var posted = await ledger.PostAsync(new StockPostingRequest(companyId, SalesDocumentTypes.Module, SalesDocumentTypes.DeliveryNote, h.Id, number,
                h.DocDate, h.DocDate, h.PartnerId, false, [.. stockRows.Select(r => new StockMovementRequest(r.Id, 1, MovementType, h.DepotId, h.WarehouseId,
                    lines[r.LineId].ItemVariantId, -r.QtyBase, null, r.LotId, null, null, r.SerialId, null, null, null)
                {
                    ConsumesReservationOfSourceLineId = lines[r.LineId].SalesOrderLineId,
                })]), cancellationToken).ConfigureAwait(false);
            movements.AddRange(posted.Movements.Select(m => new DeliveryMovement(m.SourceLineId, m.MovementId, Math.Abs(m.CostAmount))));
        }

        var rowVersion = await store.SetMovementsAsync(companyId, h.Id, movements, cancellationToken).ConfigureAwait(false);
        await links.ActivateAsync(DeliveryNoteErrors.Ref(h.Id), cancellationToken).ConfigureAwait(false);
        await orders.SyncAsync(rows.Select(r => r.SalesOrderId), today, cancellationToken).ConfigureAwait(false);

        var validated = await store.GetAsync(companyId, h.Id, 0, today, cancellationToken).ConfigureAwait(false) ?? throw DeliveryNoteErrors.NotFound();
        await outbox.EnqueueAsync(DeliveryNoteEvents.Delivered(validated, companyId, context.CorrelationId), cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DeliveryNote", h.Id, new { Number = number, h.TotalAmountRon, validated.Header.CostAmountRon, Movements = movements.Count });
        return new DeliveryNoteState(h.Id, number, DeliveryNoteStatus.Validated, rowVersion, warnings);
    }

    /// <summary>
    /// Loturile finale: cele alese in ciorna raman; liniile stocabile fara lot primesc propunerea FEFO a Stocurilor (S4), cu durata minima a clientului si fara
    /// rezervarea propriei linii de comanda; ce nu acopera propunerea (sau articolul fara lot) ramane un rand fara lot, iar Stocurile decid la iesire.
    /// </summary>
    private async Task<IReadOnlyList<DeliveryLotWrite>> LotsAsync(DeliveryNoteDetail detail, CancellationToken ct)
    {
        var h = detail.Header;
        var result = new List<DeliveryLotWrite>();
        foreach (var line in detail.Lines)
        {
            var chosen = detail.Lots.Where(t => t.LineId == line.Id).ToList();
            if (chosen.Count > 0)
            {
                result.AddRange(chosen.Select(t => new DeliveryLotWrite(line.Id, t.LotId, t.SerialId, t.LotCode, t.ExpiryDate, t.QtyBase)));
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

internal sealed class ReverseDeliveryNoteHandler(IDeliveryNoteStore store, INumberSeriesService numbers, IStockLedger ledger, IDocumentLinkService links,
    IPeriodLock periods, IPrecisionService precision, DeliveryOrderSync orders, IOutbox outbox, ICurrentContext context, IAuditScope audit, TimeProvider time)
    : ICommandHandler<ReverseDeliveryNote, DeliveryNoteState>
{
    private const string MovementType = "RETURN_FROM_CUSTOMER";

    public async Task<DeliveryNoteState> Handle(ReverseDeliveryNote request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var original = await store.GetAsync(companyId, request.Picks[0].SourceDocumentId, context.UserId, today, cancellationToken).ConfigureAwait(false)
            ?? throw DeliveryNoteErrors.NotFound();
        var h = original.Header;
        if (h.IsReversal || h.Status is not (DeliveryNoteStatus.Validated or DeliveryNoteStatus.Dispatched or DeliveryNoteStatus.Delivered))
        {
            throw OrderErrors.Locked("Se stornează doar un aviz validat, nefacturat integral și nestornat integral.");
        }

        var date = request.DocDate ?? today;
        if (date < h.DocDate)
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_INVALID_DATA", "Stornarea nu poate fi datată înaintea avizului.");
        }

        if (await periods.IsClosedAsync(companyId, date, cancellationToken).ConfigureAwait(false))
        {
            throw ErpException.Conflict(CoreErrorCodes.PeriodClosed, $"Luna datei {date:dd.MM.yyyy} este închisă.");
        }

        var info = await precision.ResolveAsync(companyId, null, null, cancellationToken).ConfigureAwait(false);
        decimal R(decimal v) => Math.Round(v, info.AmountDecimals, info.Rounding);
        var lines = new List<DeliveryReversalLineSave>();
        foreach (var (lineId, qtyBase) in request.Picks.GroupBy(p => p.SourceLineId!.Value).Select(g => (g.Key, g.Sum(p => p.Qty ?? 0m))))
        {
            var line = original.Lines.FirstOrDefault(l => l.Id == lineId) ?? throw SalesErrors.InvalidReference("O linie stornată nu este a avizului.");
            if (qtyBase > line.QtyBase - line.ReversedQtyBase - line.InvoicedQtyBase)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_DELIVERY_ALREADY_INVOICED",
                    $"Linia {line.LineNo}: cantitatea stornată depășește ce a rămas nefacturat și nestornat; partea facturată se face retur.");
            }

            // Stornarea ia din loturi in ordinea inversa a iesirii (ultimul lot iesit, primul intors), din ce n-a fost inca stornat.
            var lots = new List<DeliveryReversalLotSave>();
            var left = qtyBase;
            foreach (var lot in original.Lots.Where(t => t.LineId == line.Id).OrderByDescending(t => t.Id))
            {
                var take = Math.Min(lot.QtyBase - lot.ReversedQtyBase, left);
                if (take > 0m)
                {
                    lots.Add(new DeliveryReversalLotSave(lot.Id, take));
                    left -= take;
                }
            }

            var share = qtyBase / line.QtyBase;
            lines.Add(new DeliveryReversalLineSave((short)(lines.Count + 1), line.Id, Math.Round(line.Qty * share, 6), qtyBase, R(line.NetAmount * share),
                R(line.VatAmount * share), R(line.NetAmountRon * share), R(line.VatAmountRon * share), lots));
        }

        var number = (await numbers.NextAsync(companyId, SalesDocumentTypes.DeliveryNote, date, cancellationToken,
            choice: new NumberSeriesChoice(UserId: context.UserId)).ConfigureAwait(false)).Formatted;
        var save = new DeliveryReversalSave(h.Id, request.TransactionTypeId, number, date, request.ReasonId, request.ReasonNote?.Trim(),
            lines.Sum(l => l.NetAmount), lines.Sum(l => l.VatAmount), lines.Sum(l => l.NetAmountRon), lines.Sum(l => l.VatAmountRon), lines);
        var written = await store.ReverseAsync(companyId, save, context.UserId, cancellationToken).ConfigureAwait(false);

        // Marfa intra inapoi pe acelasi lot, la costul iesirii (cost impus, S3); liniile nestocabile n-au miscare.
        var originalLots = original.Lots.ToDictionary(t => t.Id);
        var lineOfLot = original.Lots.ToDictionary(t => t.Id, t => original.Lines.First(l => l.Id == t.LineId));
        var qtyOfLot = save.Lines.SelectMany(l => l.Lots).ToDictionary(t => t.ReversalOfLotId, t => t.QtyBase);
        var movements = new List<DeliveryMovement>();
        var stockLots = written.Lots.Where(r => lineOfLot[r.ReversalOfLotId].IsStockable).ToList();
        if (ledger.IsEnabled && stockLots.Count > 0)
        {
            var posted = await ledger.PostAsync(new StockPostingRequest(companyId, SalesDocumentTypes.Module, SalesDocumentTypes.DeliveryNote, written.Id, number,
                date, date, h.PartnerId, false, [.. stockLots.Select(r =>
                {
                    var lot = originalLots[r.ReversalOfLotId];
                    return new StockMovementRequest(r.Id, 1, MovementType, h.DepotId, h.WarehouseId, lineOfLot[r.ReversalOfLotId].ItemVariantId,
                        qtyOfLot[r.ReversalOfLotId], lot.UnitCostRon ?? 0m, lot.LotId, null, null, lot.SerialId, null, null, null);
                })]), cancellationToken).ConfigureAwait(false);
            movements.AddRange(posted.Movements.Select(m => new DeliveryMovement(m.SourceLineId, m.MovementId, Math.Abs(m.CostAmount))));
        }

        var rowVersion = await store.SetMovementsAsync(companyId, written.Id, movements, cancellationToken).ConfigureAwait(false);
        await links.ConsumeAsync(companyId, DeliveryNoteErrors.Ref(written.Id), request.TransactionTypeId,
            [.. save.Lines.Select(l => new LinkRequest(new SourceLineKey(SalesDocumentTypes.Module, SalesDocumentTypes.DeliveryNote, h.Id, l.ReversalOfLineId,
                SalesConsumptionGroups.Reverse), written.LineIds[l.LineNo], l.QtyBase, null, null))], LinkState.Active, cancellationToken).ConfigureAwait(false);
        var originalStatus = await store.MarkReversedAsync(companyId, h.Id, context.UserId, cancellationToken).ConfigureAwait(false);

        var orderIds = original.Lines.Where(l => l.SalesOrderId is not null && save.Lines.Any(s => s.ReversalOfLineId == l.Id)).Select(l => l.SalesOrderId!.Value);
        await orders.SyncAsync(orderIds, today, cancellationToken).ConfigureAwait(false);

        var reversal = await store.GetAsync(companyId, written.Id, 0, today, cancellationToken).ConfigureAwait(false) ?? throw DeliveryNoteErrors.NotFound();
        await outbox.EnqueueAsync(DeliveryNoteEvents.Reversed(reversal, originalStatus == DeliveryNoteStatus.Reversed, companyId, context.CorrelationId),
            cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DeliveryNote", h.Id, new { Reversal = written.Id, Number = number, save.NetAmountRon, request.ReasonId });
        return new DeliveryNoteState(written.Id, number, DeliveryNoteStatus.Validated, rowVersion, []);
    }
}
