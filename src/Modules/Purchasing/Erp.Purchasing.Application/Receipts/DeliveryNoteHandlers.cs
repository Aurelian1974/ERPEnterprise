using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Receipts;

internal static class DeliveryNoteErrors
{
    public static ErpException NotFound() => new(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Avizul nu există.");
}

/// <summary>Ora locală a sosirii (Europe/Bucharest, NET-15) când utilizatorul nu o dă.</summary>
internal static class ReceiptClock
{

    public static DateTime Now(TimeProvider time) => RomaniaTime.Now(time);
}

internal sealed class ListSupplierDeliveryNotesHandler(ISupplierDeliveryNoteStore store, ReceiptWarehouseAccess access, ICurrentContext context)
    : IQueryHandler<ListSupplierDeliveryNotes, IReadOnlyList<DeliveryNoteRow>>
{
    public async Task<IReadOnlyList<DeliveryNoteRow>> Handle(ListSupplierDeliveryNotes request, CancellationToken cancellationToken) =>
        await access.FilterAsync(await store.ListAsync(context.CompanyId, request.Status, request.PartnerId, request.OnlyPending, cancellationToken).ConfigureAwait(false),
            r => r.WarehouseId, cancellationToken).ConfigureAwait(false);
}

internal sealed class GetSupplierDeliveryNoteHandler(ISupplierDeliveryNoteStore store, ReceiptWarehouseAccess access, ICurrentContext context)
    : IQueryHandler<GetSupplierDeliveryNote, DeliveryNoteDetail>
{
    public async Task<DeliveryNoteDetail> Handle(GetSupplierDeliveryNote request, CancellationToken cancellationToken)
    {
        var detail = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DeliveryNoteErrors.NotFound();
        await access.EnsureAsync(detail.Header.WarehouseId, DeliveryNoteErrors.NotFound, cancellationToken).ConfigureAwait(false);
        return detail;
    }
}

internal sealed class SaveSupplierDeliveryNoteHandler(ISupplierDeliveryNoteStore store, IPurchaseOrderStore orders, INumberSeriesService numbers, IPrecisionService precision,
    IWarehouseLookup warehouses, ITransactionTypeService transactions, IOutbox outbox, Suppliers.SupplierBlockGuard blocks, ICurrentContext context, TimeProvider time,
    IAuditScope audit) : ICommandHandler<SaveSupplierDeliveryNote, DeliveryNoteSaved>
{
    public async Task<DeliveryNoteSaved> Handle(SaveSupplierDeliveryNote request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        if (request.Id is null)
        {
            var transaction = await ManualTransactions.RequireAsync(transactions, companyId, request.TransactionTypeId, PurchaseDocumentTypes.SupplierDeliveryNote,
                cancellationToken).ConfigureAwait(false);
            request = request with { TransactionTypeId = transaction.Id };
            await blocks.EnsureNotBlockedAsync(request.PartnerId, cancellationToken).ConfigureAwait(false);
        }

        await ReceiptWarehouses.EnsureUsableAsync(warehouses, context, request.WarehouseId, cancellationToken).ConfigureAwait(false);
        await ReceiptWarehouses.EnsureDepotAsync(warehouses, companyId, request.DepotId, cancellationToken).ConfigureAwait(false);
        var existing = request.Id is { } id
            ? await store.GetAsync(companyId, id, cancellationToken).ConfigureAwait(false) ?? throw DeliveryNoteErrors.NotFound()
            : null;
        if (existing is not null)
        {
            await ReceiptWarehouses.EnsureUsableAsync(warehouses, context, existing.Header.WarehouseId, cancellationToken).ConfigureAwait(false);
        }

        IReadOnlyList<DeliveryNoteLineSave>? lines = null;
        if (request.Lines is { Count: > 0 })
        {
            var data = await orders.LoadLineDataAsync(companyId, request.PartnerId, [.. request.Lines.Select(l => new OrderItemKey(l.ItemVariantId, l.UomId)).Distinct()],
                cancellationToken).ConfigureAwait(false);
            var items = data.Items.ToDictionary(i => (i.ItemVariantId, i.RequestedUomId));
            var info = await precision.ResolveAsync(companyId, null, null, cancellationToken).ConfigureAwait(false);
            var built = new List<DeliveryNoteLineSave>();
            foreach (var (line, index) in request.Lines.Select((l, i) => (l, i)))
            {
                if (!items.TryGetValue((line.ItemVariantId, line.UomId), out var item))
                {
                    throw ReceiptErrors.Reference("O linie are o variantă de articol inexistentă.");
                }

                if (item.FactorToBase is not { } factor || factor <= 0m)
                {
                    throw new ErpException(ErpErrorKind.Validation, "PURCH_UOM_NOT_IN_ITEM_SET", "O linie are o unitate de măsură care nu face parte din setul articolului.");
                }

                built.Add(new DeliveryNoteLineSave(index + 1, line.ItemVariantId, item.UomId, line.Qty, precision.RoundQuantity(line.Qty * factor, info), line.SupplierItemCode,
                    line.DeclaredLotCode, line.DeclaredExpiryDate, line.UnitPrice));
            }

            lines = built;
        }

        var arrivedAt = request.ArrivedAt ?? ReceiptClock.Now(time);
        var number = existing?.Header.Number ?? (await numbers.NextAsync(companyId, PurchaseDocumentTypes.SupplierDeliveryNote, DateOnly.FromDateTime(arrivedAt), cancellationToken)
            .ConfigureAwait(false)).Formatted;
        var written = await store.SaveAsync(companyId, new DeliveryNoteSave(request.Id, request.TransactionTypeId, existing is null ? number : null, request.PartnerId, request.DepotId,
            request.WarehouseId, request.SupplierDocNo, request.SupplierDocDate, arrivedAt, request.VehicleNo, request.DriverName, request.CarrierPartnerId, request.TransportUit,
            request.Notes, lines, request.RowVersion), context.UserId, cancellationToken).ConfigureAwait(false);

        if (existing is null)
        {
            var saved = await store.GetAsync(companyId, written.Id, cancellationToken).ConfigureAwait(false) ?? throw DeliveryNoteErrors.NotFound();
            await PublishAsync(saved, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Purch.SupplierDeliveryNote", written.Id, new { Number = number, request.SupplierDocNo, Created = existing is null });
        return new DeliveryNoteSaved(written.Id, number, written.RowVersion);
    }

    private Task PublishAsync(DeliveryNoteDetail note, CancellationToken ct) =>
        outbox.EnqueueAsync(new AvizFurnizorInregistrat(note.Header.Id, note.Header.PartnerId, note.Header.WarehouseId, note.Header.SupplierDocNo, note.Header.ArrivedAt,
            [.. note.Lines.Select(l => new DeliveryNoteEventLine(l.ItemVariantId, l.QtyBase))]) { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, ct);
}

internal sealed class GenerateSupplierDeliveryNoteHandler(ISupplierDeliveryNoteStore store, IGoodsReceiptStore receipts, IDocumentLinkService links, INumberSeriesService numbers,
    IPrecisionService precision, IWarehouseLookup warehouses, IOutbox outbox, Suppliers.SupplierBlockGuard blocks, ICurrentContext context, TimeProvider time,
    IAuditScope audit) : ICommandHandler<GenerateSupplierDeliveryNote, DeliveryNoteSaved>
{
    public async Task<DeliveryNoteSaved> Handle(GenerateSupplierDeliveryNote request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var picks = request.Picks.Where(p => p.SourceLineId is not null)
            .GroupBy(p => (p.SourceDocumentType, p.SourceDocumentId, SourceLineId: p.SourceLineId!.Value))
            .Select(g => (g.Key, Qty: g.Sum(p => p.Qty ?? 0m))).ToList();
        var rows = (await receipts.GetSourceLinesAsync(companyId, request.Picks, cancellationToken).ConfigureAwait(false))
            .ToDictionary(r => (r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId));
        if (picks.Any(p => !rows.ContainsKey(p.Key)))
        {
            throw ReceiptErrors.Reference("O linie aleasă nu există în firma curentă.");
        }

        var first = rows[picks[0].Key];
        if (rows.Values.Any(r => r.PartnerId != first.PartnerId))
        {
            throw new ErpException(ErpErrorKind.Validation, PurchaseReceiptErrorCodes.ReceiptMixedSources, "Avizul preia comenzi ale unui singur furnizor.");
        }

        await blocks.EnsureNotBlockedAsync(first.PartnerId, cancellationToken).ConfigureAwait(false);

        // Gestiunea avizului: cea aleasa, altfel a comenzii; comanda fara gestiune o cere.
        var warehouseId = request.WarehouseId ?? first.WarehouseId
            ?? throw new ErpException(ErpErrorKind.Validation, PurchaseReceiptErrorCodes.ReceiptWarehouseInvalid, "Alegeți gestiunea în care intră marfa.");
        await ReceiptWarehouses.EnsureUsableAsync(warehouses, context, warehouseId, cancellationToken).ConfigureAwait(false);
        var info = await precision.ResolveAsync(companyId, null, null, cancellationToken).ConfigureAwait(false);
        var lines = picks.Select((p, i) =>
        {
            var row = rows[p.Key];
            return new DeliveryNoteLineSave(i + 1, row.ItemVariantId, row.UomId, precision.RoundQuantity(p.Qty / row.UomFactor, info), p.Qty, null, null, null, row.UnitPrice);
        }).ToList();

        var arrivedAt = request.ArrivedAt ?? ReceiptClock.Now(time);
        var number = (await numbers.NextAsync(companyId, PurchaseDocumentTypes.SupplierDeliveryNote, DateOnly.FromDateTime(arrivedAt), cancellationToken).ConfigureAwait(false)).Formatted;
        var written = await store.SaveAsync(companyId, new DeliveryNoteSave(null, request.TransactionTypeId, number, first.PartnerId, null, warehouseId, request.SupplierDocNo,
            request.SupplierDocDate, arrivedAt, request.VehicleNo, request.DriverName, request.CarrierPartnerId, request.TransportUit, request.Notes, lines, null), context.UserId,
            cancellationToken).ConfigureAwait(false);

        // Avizul nu are ciorna: legaturile DELIVER sunt active din prima (A4 3.1).
        var requests = picks.Select((p, i) => new LinkRequest(new SourceLineKey(PurchaseDocumentTypes.Module, p.Key.SourceDocumentType, p.Key.SourceDocumentId, p.Key.SourceLineId,
            PurchaseConsumptionGroups.Deliver), written.LineIds[i + 1], p.Qty, null, null)).ToList();
        var dest = new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.SupplierDeliveryNote, written.Id);
        await links.ConsumeAsync(companyId, dest, request.TransactionTypeId, requests, LinkState.Active, cancellationToken).ConfigureAwait(false);

        var saved = await store.GetAsync(companyId, written.Id, cancellationToken).ConfigureAwait(false) ?? throw DeliveryNoteErrors.NotFound();
        await outbox.EnqueueAsync(new AvizFurnizorInregistrat(written.Id, saved.Header.PartnerId, saved.Header.WarehouseId, saved.Header.SupplierDocNo, saved.Header.ArrivedAt,
            [.. saved.Lines.Select(l => new DeliveryNoteEventLine(l.ItemVariantId, l.QtyBase))]) { CompanyId = companyId, CorrelationId = context.CorrelationId }, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Purch.SupplierDeliveryNote", written.Id, new { Number = number, request.SupplierDocNo, Generated = true, Lines = lines.Count });
        return new DeliveryNoteSaved(written.Id, number, written.RowVersion);
    }
}

internal sealed class CancelSupplierDeliveryNoteHandler(ISupplierDeliveryNoteStore store, IDocumentLinkService links, ReceiptWarehouseAccess access, ICurrentContext context,
    IAuditScope audit) : ICommandHandler<CancelSupplierDeliveryNote, bool>
{
    public async Task<bool> Handle(CancelSupplierDeliveryNote request, CancellationToken cancellationToken)
    {
        var note = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DeliveryNoteErrors.NotFound();
        await access.EnsureAsync(note.Header.WarehouseId, DeliveryNoteErrors.NotFound, cancellationToken).ConfigureAwait(false);
        await store.CancelAsync(context.CompanyId, request.Id, context.UserId, cancellationToken).ConfigureAwait(false);
        // Cantitatea preluata din comanda redevine disponibila (A4 3.1): legaturile DELIVER ale avizului se dezactiveaza in aceeasi tranzactie.
        await links.DeactivateAsync(new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.SupplierDeliveryNote, request.Id), cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierDeliveryNote", request.Id, new { Cancelled = true });
        return true;
    }
}
