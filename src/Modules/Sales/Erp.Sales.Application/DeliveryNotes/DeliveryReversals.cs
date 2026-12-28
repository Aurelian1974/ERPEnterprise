using Erp.Core.Contracts;
using Erp.Sales.Application.Orders;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.DeliveryNotes;

/// <summary>
/// Stornarea avizului nefacturat (AV-STO, V4 3.8): validata direct (corectia) sau in ciorna (refuzul la livrare, validata cand marfa ajunge inapoi). Marfa
/// intra pe aceleasi loturi, la costul iesirii (la consignatie: transferul invers din gestiunea clientului); comanda isi recapata restul si rezervarea;
/// AvizStornat cu blocul de contare invers.
/// </summary>
public sealed class DeliveryReversals(IDeliveryNoteStore store, INumberSeriesService numbers, IStockLedger ledger, IDocumentLinkService links,
    IPeriodLock periods, IPrecisionService precision, DeliveryOrderSync orders, IOutbox outbox, ICurrentContext context, TimeProvider time,
    ISalesExceptionWriter? exceptions = null)
{
    private const string ReturnMovement = "RETURN_FROM_CUSTOMER";

    /// <summary>Creeaza stornarea liniilor date (cantitati in UM de baza) ale avizului original; refuzul cere stornarea in ciorna si da 52364 dupa factura.</summary>
    public async Task<DeliveryNoteState> CreateAsync(SalesDeliveryNoteDetail note, IReadOnlyList<(long LineId, decimal QtyBase)> picks, int transactionTypeId,
        int reasonId, string? reasonNote, DateOnly? docDate, bool refusal, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(note);
        ArgumentNullException.ThrowIfNull(picks);
        var companyId = context.CompanyId;
        var h = note.Header;
        if (h.IsReversal || h.Status is not (SalesDeliveryNoteStatus.Validated or SalesDeliveryNoteStatus.Dispatched or SalesDeliveryNoteStatus.Delivered))
        {
            throw OrderErrors.Locked("Se stornează doar un aviz validat, nefacturat integral și nestornat integral.");
        }

        var date = docDate ?? SalesDays.Today(time);
        if (date < h.DocDate)
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_INVALID_DATA", "Stornarea nu poate fi datată înaintea avizului.");
        }

        await EnsureOpenAsync(date, ct).ConfigureAwait(false);
        var info = await precision.ResolveAsync(companyId, null, null, ct).ConfigureAwait(false);
        var number = refusal ? null : await NextNumberAsync(date, ct).ConfigureAwait(false);

        // Restul, loturile si valoarea stornarii vin din ce a iesit deja din aviz, deci avizul se reciteste cu randul lui blocat: alta stornare, un retur sau o
        // factura simultana a fost salvata inainte sau asteapta. Blocarea vine dupa numar, ca la factura si la nota de credit.
        await store.LockAsync(companyId, [h.Id], ct).ConfigureAwait(false);
        var original = await store.GetAsync(companyId, h.Id, 0, SalesDays.Today(time), ct).ConfigureAwait(false) ?? throw DeliveryNoteErrors.NotFound();
        var lines = new List<DeliveryReversalLineSave>();
        foreach (var (lineId, qtyBase) in picks.GroupBy(p => p.LineId).Select(g => (g.Key, g.Sum(p => p.QtyBase))))
        {
            var line = original.Lines.FirstOrDefault(l => l.Id == lineId) ?? throw SalesErrors.InvalidReference("O linie stornată nu este a avizului.");
            if (qtyBase > line.ReversibleQtyBase)
            {
                throw refusal && line.InvoicedQtyBase > 0m
                    ? new ErpException(ErpErrorKind.Conflict, "SALES_REFUSAL_AFTER_INVOICE",
                        $"Linia {line.LineNo} e deja facturată; refuzul se înregistrează ca retur de la client (RC-AV).")
                    : new ErpException(ErpErrorKind.Conflict, "SALES_DELIVERY_ALREADY_INVOICED",
                        $"Linia {line.LineNo}: cantitatea stornată depășește ce a rămas nefacturat și nestornat; partea facturată se face retur.");
            }

            // Stornarea ia din loturi in ordinea inversa a iesirii (ultimul lot iesit, primul intors), din ce n-a fost inca stornat (validat sau in ciorna).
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

            decimal Part(decimal total) => DeliveredValue.Part(total, line.QtyBase, line.SettledQtyBase, qtyBase, info);
            lines.Add(new DeliveryReversalLineSave((short)(lines.Count + 1), line.Id, PrecisionRounding.Stored(line.Qty * qtyBase / line.QtyBase), qtyBase,
                Part(line.NetAmount), Part(line.VatAmount), Part(line.NetAmountRon), Part(line.VatAmountRon), lots));
        }

        var save = new DeliveryReversalSave(h.Id, transactionTypeId, number, date, reasonId, reasonNote?.Trim(), lines.Sum(l => l.NetAmount),
            lines.Sum(l => l.VatAmount), lines.Sum(l => l.NetAmountRon), lines.Sum(l => l.VatAmountRon), lines, Draft: refusal);
        var written = await store.ReverseAsync(companyId, save, context.UserId, ct).ConfigureAwait(false);
        await links.ConsumeAsync(companyId, DeliveryNoteErrors.Ref(written.Id), transactionTypeId,
            [.. save.Lines.Select(l => new LinkRequest(new SourceLineKey(SalesDocumentTypes.Module, SalesDocumentTypes.DeliveryNote, h.Id, l.ReversalOfLineId,
                SalesConsumptionGroups.Reverse), written.LineIds[l.LineNo], l.QtyBase, null, null))], refusal ? LinkState.Draft : LinkState.Active, ct)
            .ConfigureAwait(false);
        if (refusal)
        {
            return new DeliveryNoteState(written.Id, null, SalesDeliveryNoteStatus.Draft, written.RowVersion, []);
        }

        var qtyOfLot = save.Lines.SelectMany(l => l.Lots).ToDictionary(t => t.ReversalOfLotId, t => t.QtyBase);
        return await PostAsync(original, written.Id, number!, date, [.. written.Lots.Select(r => (r.Id, r.ReversalOfLotId, qtyOfLot[r.ReversalOfLotId]))], ct)
            .ConfigureAwait(false);
    }

    /// <summary>Valideaza stornarea in ciorna (refuzul): marfa a ajuns inapoi; numarul, miscarile, legaturile active.</summary>
    public async Task<DeliveryNoteState> ValidateDraftAsync(SalesDeliveryNoteDetail draft, byte[] rowVersion, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var companyId = context.CompanyId;
        var h = draft.Header;
        var original = await store.GetAsync(companyId, h.ReversalOfId!.Value, 0, SalesDays.Today(time), ct).ConfigureAwait(false)
            ?? throw DeliveryNoteErrors.NotFound();
        await EnsureOpenAsync(h.DocDate, ct).ConfigureAwait(false);
        var number = await NextNumberAsync(h.DocDate, ct).ConfigureAwait(false);
        await store.ValidateReversalAsync(companyId, h.Id, number, rowVersion, context.UserId, ct).ConfigureAwait(false);
        await links.ActivateAsync(DeliveryNoteErrors.Ref(h.Id), ct).ConfigureAwait(false);
        return await PostAsync(original, h.Id, number, h.DocDate, [.. draft.Lots.Select(t => (t.Id, t.ReversalOfLotId!.Value, t.QtyBase))], ct)
            .ConfigureAwait(false);
    }

    private async Task<DeliveryNoteState> PostAsync(SalesDeliveryNoteDetail original, long reversalId, string number, DateOnly date,
        IReadOnlyList<(long Id, long ReversalOfLotId, decimal QtyBase)> lots, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var h = original.Header;
        var originalLots = original.Lots.ToDictionary(t => t.Id);
        var lineOfLot = original.Lots.ToDictionary(t => t.Id, t => original.Lines.First(l => l.Id == t.LineId));

        // Marfa intra inapoi pe acelasi lot, la costul iesirii (cost impus, S3); la consignatie, transferul invers din gestiunea clientului.
        var movements = new List<DeliveryMovement>();
        var stockLots = lots.Where(r => lineOfLot[r.ReversalOfLotId].IsStockable).ToList();
        if (ledger.IsEnabled && stockLots.Count > 0)
        {
            var requests = new List<StockMovementRequest>();
            foreach (var r in stockLots)
            {
                var lot = originalLots[r.ReversalOfLotId];
                var variant = lineOfLot[r.ReversalOfLotId].ItemVariantId;
                if (h.ConsignmentWarehouseId is { } consignment)
                {
                    requests.Add(new StockMovementRequest(r.Id, 1, "TRANSFER_OUT", null, consignment, variant, -r.QtyBase, null, lot.LotId, null, null, lot.SerialId,
                        null, null, null));
                    requests.Add(new StockMovementRequest(r.Id, 2, "TRANSFER_IN", h.DepotId, h.WarehouseId, variant, r.QtyBase, null, lot.LotId, null, null,
                        lot.SerialId, null, null, null));
                }
                else
                {
                    requests.Add(new StockMovementRequest(r.Id, 1, ReturnMovement, h.DepotId, h.WarehouseId, variant, r.QtyBase, lot.UnitCostRon ?? 0m, lot.LotId,
                        null, null, lot.SerialId, null, null, null));
                }
            }

            var posted = await ledger.PostAsync(new StockPostingRequest(companyId, SalesDocumentTypes.Module, SalesDocumentTypes.DeliveryNote, reversalId, number,
                date, date, h.PartnerId, false, requests), ct).ConfigureAwait(false);
            movements.AddRange(posted.Movements.Where(m => h.ConsignmentWarehouseId is null || m.QtyBase > 0m)
                .Select(m => new DeliveryMovement(m.SourceLineId, m.MovementId, Math.Abs(m.CostAmount))));
        }

        var rowVersion = await store.SetMovementsAsync(companyId, reversalId, movements, ct).ConfigureAwait(false);
        var originalStatus = await store.MarkReversedAsync(companyId, h.Id, context.UserId, ct).ConfigureAwait(false);
        var today = SalesDays.Today(time);
        var reversal = await store.GetAsync(companyId, reversalId, 0, today, ct).ConfigureAwait(false) ?? throw DeliveryNoteErrors.NotFound();
        var reversedLines = reversal.Lines.Select(l => l.ReversalOfLineId).ToHashSet();
        await orders.SyncAsync(original.Lines.Where(l => l.SalesOrderId is not null && reversedLines.Contains(l.Id)).Select(l => l.SalesOrderId!.Value), today, ct)
            .ConfigureAwait(false);
        await outbox.EnqueueAsync(DeliveryNoteEvents.Reversed(original, reversal, originalStatus == SalesDeliveryNoteStatus.Reversed, companyId, context.CorrelationId), ct)
            .ConfigureAwait(false);
        if (exceptions is not null && h.Status is SalesDeliveryNoteStatus.Dispatched or SalesDeliveryNoteStatus.Delivered)
        {
            // Jurnalul de exceptii (V7 3.7): avizul stornat dupa plecarea marfii (expediat sau livrat), pe stornare, cu motivul ei.
            var r = reversal.Header;
            await exceptions.WriteAsync(new SalesExceptionDto(companyId, SalesExceptionCodes.DeliveryReversedAfterDispatch, SalesDocumentTypes.DeliveryNote,
                reversalId, null, h.PartnerId, null, r.NetAmountRon, System.Text.Json.JsonSerializer.Serialize(new
                {
                    Original = h.Number, Reversal = number, OriginalStatus = h.Status.ToString(), Lines = reversal.Lines.Count,
                }), r.CreatedBy, context.UserId, r.ReasonNote is null ? string.Empty : r.ReasonNote, r.ReasonId), ct).ConfigureAwait(false);
        }

        return new DeliveryNoteState(reversalId, number, SalesDeliveryNoteStatus.Validated, rowVersion, []);
    }

    private async Task EnsureOpenAsync(DateOnly date, CancellationToken ct)
    {
        if (await periods.IsClosedAsync(context.CompanyId, date, ct).ConfigureAwait(false))
        {
            throw ErpException.Conflict(CoreErrorCodes.PeriodClosed, $"Luna datei {date:dd.MM.yyyy} este închisă.");
        }
    }

    private async Task<string> NextNumberAsync(DateOnly date, CancellationToken ct) =>
        (await numbers.NextAsync(context.CompanyId, SalesDocumentTypes.DeliveryNote, date, ct, choice: new NumberSeriesChoice(UserId: context.UserId))
            .ConfigureAwait(false)).Formatted;
}

internal sealed class ReverseDeliveryNoteHandler(IDeliveryNoteStore store, DeliveryReversals reversals, ICurrentContext context, IAuditScope audit,
    TimeProvider time) : ICommandHandler<ReverseDeliveryNote, DeliveryNoteState>
{
    public async Task<DeliveryNoteState> Handle(ReverseDeliveryNote request, CancellationToken cancellationToken)
    {
        var original = await store.GetAsync(context.CompanyId, request.Picks[0].SourceDocumentId, context.UserId, SalesDays.Today(time), cancellationToken)
            .ConfigureAwait(false) ?? throw DeliveryNoteErrors.NotFound();
        var state = await reversals.CreateAsync(original, [.. request.Picks.Select(p => (p.SourceLineId!.Value, p.Qty ?? 0m))], request.TransactionTypeId,
            request.ReasonId, request.ReasonNote, request.DocDate, false, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DeliveryNote", original.Header.Id, new { Reversal = state.Id, state.Number, request.ReasonId });
        return state;
    }
}
