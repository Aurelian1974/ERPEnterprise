using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Sales.Application.DeliveryNotes;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.DeliveryOrders;

internal sealed class GetDeliveryOrdersHandler(IDeliveryOrderStore store, ICurrentContext context)
    : IQueryHandler<GetDeliveryOrders, IReadOnlyList<DeliveryOrderRow>>
{
    public Task<IReadOnlyList<DeliveryOrderRow>> Handle(GetDeliveryOrders request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request, cancellationToken);
}

internal sealed class GetDeliveryOrderHandler(IDeliveryOrderStore store, ICurrentContext context) : IQueryHandler<GetDeliveryOrder, DeliveryOrderDetail>
{
    public async Task<DeliveryOrderDetail> Handle(GetDeliveryOrder request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DeliveryOrderErrors.NotFound();
}

/// <summary>
/// Liniile dispozitiei din liniile comenzilor (V4 3.1): comenzi livrabile, o gestiune care livreaza prin dispozitie (DeliveryOrderMode 1 sau 2), cantitatea
/// cel mult restul liber, masa bruta din articol, prioritatea cea mai mare a comenzilor; legaturile PREPARE pe liniile comenzii.
/// </summary>
public sealed class DeliveryOrderLines(DeliveryNoteBuilder builder, IWarehouseLookup warehouses, ICurrentContext context)
{
    public async Task<(IReadOnlyList<DeliveryOrderLineSave> Lines, IReadOnlyList<DeliverySourceLine> Rows, byte Priority, decimal GrossWeightKg)> BuildAsync(
        IReadOnlyList<(long LineId, decimal QtyBase)> picks, CancellationToken ct)
    {
        var rows = await builder.OrderLinesAsync(picks.Select(p => p.LineId), ct).ConfigureAwait(false);
        if (rows.Count == 0 || picks.Any(p => rows.All(r => r.LineId != p.LineId)))
        {
            throw SalesErrors.InvalidReference("O linie aleasă nu este o linie de articol a unei comenzi a firmei.");
        }

        if (rows.Select(r => r.WarehouseId).Distinct().Count() > 1)
        {
            throw DeliveryOrderErrors.WarehouseMixed();
        }

        var warehouse = await warehouses.GetAsync(rows[0].WarehouseId, ct).ConfigureAwait(false);
        if (warehouse is null || warehouse.CompanyId != context.CompanyId || !warehouse.IsActive)
        {
            throw SalesErrors.InvalidReference("Gestiunea comenzilor nu există în firmă sau este inactivă.");
        }

        if (warehouse.DeliveryOrderMode == 0)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_DO_NOT_ALLOWED",
                $"Gestiunea {warehouse.Code} livrează doar cu aviz direct, fără dispoziție de livrare.");
        }

        var lines = new List<DeliveryOrderLineSave>();
        foreach (var (lineId, qty) in picks)
        {
            var row = rows.First(r => r.LineId == lineId);
            DeliveryNoteBuilder.EnsureDeliverable(row);
            if (qty > row.FreeQtyBase)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_DELIVERY_OVER_OPEN",
                    $"Comanda {row.SalesOrderNumber}: cantitatea de pregătit ({qty:0.###}) depășește restul liber de livrat ({row.FreeQtyBase:0.###}).");
            }

            lines.Add(new DeliveryOrderLineSave((short)(lines.Count + 1), lineId, row.PartnerId, row.DeliveryPointId, row.ItemVariantId, qty,
                row.MinShelfLifeDays, Indicator.Round(row.UnitGrossWeightKg * qty, 3)));
        }

        return (lines, rows, rows.Min(r => r.ReservationPriority), lines.Sum(l => l.GrossWeightKg));
    }

    public static IReadOnlyList<LinkRequest> Links(IReadOnlyList<DeliveryOrderLineSave> lines, IReadOnlyDictionary<short, long> lineIds,
        IReadOnlyList<DeliverySourceLine> rows) =>
        [.. lines.Select(l => new LinkRequest(new SourceLineKey(SalesDocumentTypes.Module, SalesDocumentTypes.Order,
            rows.First(r => r.LineId == l.SalesOrderLineId).SalesOrderId, l.SalesOrderLineId, SalesConsumptionGroups.Prepare), lineIds[l.LineNo],
            l.QtyRequested, null, null))];

    /// <summary>Legaturile PREPARE ale dispozitiei citite: cantitatea data de selector (cerutul sau pregatitul), doar cele pozitive.</summary>
    public static IReadOnlyList<LinkRequest> Links(DeliveryOrderDetail order, Func<DeliveryOrderLineDto, decimal> qty) =>
        [.. order.Lines.Where(l => qty(l) > 0m).Select(l => new LinkRequest(new SourceLineKey(SalesDocumentTypes.Module, SalesDocumentTypes.Order,
            l.SalesOrderId, l.SalesOrderLineId, SalesConsumptionGroups.Prepare), l.Id, qty(l), null, null))];
}

/// <summary>
/// Rezervarile specifice ale alegerilor (V4 3.1, decizia 2; S5 decizia 2): cheia e alegerea (-Id, ca sa nu se suprapuna cu liniile comenzii, aceeasi
/// sursa „sales”), lotul ei si cantitatea tinuta (pregatita sau propusa). Blocajul generic al liniei de comanda exclude ce e in pregatire, deci se reface
/// intai comanda (cand dispozitia intra sau iese din pregatire), apoi alegerile.
/// </summary>
public sealed class PickReservations(IStockLedger ledger, ICurrentContext context)
{
    public static long KeyOf(long pickId) => -pickId;

    public async Task ReserveAsync(DeliveryOrderDetail order, IEnumerable<DeliveryOrderPickDto> picks, CancellationToken ct)
    {
        var h = order.Header;
        var lines = order.Lines.ToDictionary(l => l.Id);
        foreach (var pick in picks)
        {
            var line = lines[pick.LineId];
            if (!line.IsStockable || pick.HeldQtyBase <= 0m)
            {
                await ReleaseAsync([pick.Id], ct).ConfigureAwait(false);
                continue;
            }

            await ledger.ReserveAsync(new ReservationRequest(context.CompanyId, SalesDocumentTypes.Module, SalesDocumentTypes.DeliveryOrder, h.Id,
                KeyOf(pick.Id), h.DepotId, h.WarehouseId, line.ItemVariantId, pick.LotId, pick.SerialId, pick.HeldQtyBase, ReservationKind.Firm,
                line.PartnerId, h.PlannedDate, h.Priority, null, AllowWaiting: true), ct).ConfigureAwait(false);
        }
    }

    public async Task ReleaseAsync(IEnumerable<long> pickIds, CancellationToken ct)
    {
        foreach (var id in pickIds.Distinct())
        {
            await ledger.ReleaseAsync(context.CompanyId, SalesDocumentTypes.Module, KeyOf(id), ReleaseReason.Manual, ct).ConfigureAwait(false);
        }
    }
}

internal static class DeliveryOrderChecks
{
    public static void EnsureVersion(DeliveryOrderDetail order, byte[] rowVersion)
    {
        if (!order.Header.RowVersion.AsSpan().SequenceEqual(rowVersion))
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_CONCURRENCY_CONFLICT", "Dispoziția a fost schimbată de alt utilizator; reîncărcați datele.");
        }
    }

    public static void EnsureStatus(DeliveryOrderDetail order, string message, params DeliveryOrderStatus[] allowed)
    {
        if (!allowed.Contains(order.Header.Status))
        {
            throw DeliveryOrderErrors.Locked(message);
        }
    }
}

internal sealed class GenerateDeliveryOrderHandler(IDeliveryOrderStore store, DeliveryOrderLines builder, ITransactionTypeService transactions,
    INumberSeriesService numbers, IDocumentLinkService links, ICurrentContext context, IAuditScope audit, TimeProvider time)
    : ICommandHandler<GenerateDeliveryOrder, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(GenerateDeliveryOrder request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var picks = request.Picks.GroupBy(p => p.SourceLineId!.Value).Select(g => (g.Key, g.Sum(p => p.Qty ?? 0m))).ToList();
        var (lines, rows, priority, weight) = await builder.BuildAsync(picks, cancellationToken).ConfigureAwait(false);
        var transaction = await transactions.GetAsync(request.TransactionTypeId, cancellationToken).ConfigureAwait(false);
        var today = SalesDays.Today(time);
        var number = (await numbers.NextAsync(companyId, SalesDocumentTypes.DeliveryOrder, today, cancellationToken,
            choice: new NumberSeriesChoice(UserId: context.UserId)).ConfigureAwait(false)).Formatted;
        var save = new DeliveryOrderSave(null, transaction.Id, number, today, rows[0].WarehouseId, null, request.PlannedDate ?? today, null,
            request.AssignedToUserId, priority, null, null, weight, null, string.IsNullOrWhiteSpace(request.NoteToWarehouse) ? null : request.NoteToWarehouse.Trim());
        var written = await store.SaveAsync(companyId, save, lines, null, context.UserId, cancellationToken).ConfigureAwait(false);
        await links.ConsumeAsync(companyId, DeliveryOrderErrors.Ref(written.Id), transaction.Id, DeliveryOrderLines.Links(lines, written.LineIds, rows),
            LinkState.Draft, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DeliveryOrder", written.Id, new { Number = number, save.WarehouseId, Lines = lines.Count });
        return new SalesDocumentSaved(written.Id, written.RowVersion, []);
    }
}

internal sealed class SaveDeliveryOrderHandler(IDeliveryOrderStore store, DeliveryOrderLines builder, IDocumentLinkService links, ICurrentContext context,
    IAuditScope audit) : ICommandHandler<SaveDeliveryOrder, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(SaveDeliveryOrder request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var order = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DeliveryOrderErrors.NotFound();
        var h = order.Header;
        IReadOnlyList<DeliveryOrderLineSave>? lines = null;
        IReadOnlyList<DeliverySourceLine> rows = [];
        var weight = request.GrossWeightKg;
        var priority = request.Priority ?? h.Priority;
        if (request.Lines is { } input)
        {
            if (h.Status != DeliveryOrderStatus.Draft)
            {
                throw DeliveryOrderErrors.Locked("Liniile unei dispoziții lansate nu se schimbă; retrageți-o întâi în ciornă.");
            }

            (lines, rows, var linePriority, var lineWeight) = await builder.BuildAsync(
                [.. input.GroupBy(l => l.SalesOrderLineId).Select(g => (g.Key, g.Sum(l => l.QtyBase)))], cancellationToken).ConfigureAwait(false);
            if (rows[0].WarehouseId != h.WarehouseId)
            {
                throw DeliveryOrderErrors.WarehouseMixed();
            }

            weight ??= lineWeight;
            priority = request.Priority ?? linePriority;
        }

        var save = new DeliveryOrderSave(h.Id, h.TransactionTypeId, h.Number, h.DocDate, h.WarehouseId, h.DepotId, request.PlannedDate, h.DeliveryPlanId,
            request.AssignedToUserId, priority, request.PackagesCount, request.PalletsCount, weight, request.VolumeM3,
            string.IsNullOrWhiteSpace(request.NoteToWarehouse) ? null : request.NoteToWarehouse.Trim());
        var written = await store.SaveAsync(companyId, save, lines, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        if (lines is not null)
        {
            await links.ConsumeAsync(companyId, DeliveryOrderErrors.Ref(h.Id), h.TransactionTypeId, DeliveryOrderLines.Links(lines, written.LineIds, rows),
                LinkState.Draft, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Sales.DeliveryOrder", h.Id, new { request.PlannedDate, request.AssignedToUserId, Lines = lines?.Count });
        return new SalesDocumentSaved(h.Id, written.RowVersion, []);
    }
}

internal sealed class DeleteDeliveryOrderHandler(IDeliveryOrderStore store, IDocumentLinkService links, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<DeleteDeliveryOrder, bool>
{
    public async Task<bool> Handle(DeleteDeliveryOrder request, CancellationToken cancellationToken)
    {
        var order = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DeliveryOrderErrors.NotFound();
        DeliveryOrderChecks.EnsureStatus(order, "Se șterge doar dispoziția în ciornă; cea lansată se anulează.", DeliveryOrderStatus.Draft);
        await links.DeactivateAsync(DeliveryOrderErrors.Ref(request.Id), cancellationToken).ConfigureAwait(false);
        await store.DeleteAsync(context.CompanyId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DeliveryOrder", request.Id, new { Deleted = true });
        return true;
    }
}

internal sealed class ReleaseDeliveryOrderHandler(IDeliveryOrderStore store, DeliveryNoteBuilder builder, IStockLedger ledger, PickReservations reservations,
    DeliveryOrderSync orders, IDocumentLinkService links, IOutbox outbox, ICurrentContext context, IAuditScope audit, TimeProvider time)
    : ICommandHandler<ReleaseDeliveryOrder, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(ReleaseDeliveryOrder request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var order = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DeliveryOrderErrors.NotFound();
        DeliveryOrderChecks.EnsureStatus(order, "Se lansează doar dispoziția în ciornă.", DeliveryOrderStatus.Draft);
        if (order.Lines.Count == 0)
        {
            throw DeliveryOrderErrors.Locked("Dispoziția nu are linii.");
        }

        // Comenzile trebuie sa fie inca livrabile si restul liber sa acopere cerutul (intre timp pot fi avize directe sau alte dispozitii).
        var rows = await builder.OrderLinesAsync(order.Lines.Select(l => l.SalesOrderLineId), cancellationToken).ConfigureAwait(false);
        foreach (var group in order.Lines.GroupBy(l => l.SalesOrderLineId))
        {
            var row = rows.First(r => r.LineId == group.Key);
            DeliveryNoteBuilder.EnsureDeliverable(row);
            if (group.Sum(l => l.QtyRequested) > row.FreeQtyBase)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_DELIVERY_OVER_OPEN",
                    $"Comanda {row.SalesOrderNumber}: cerutul depășește restul liber de livrat ({row.FreeQtyBase:0.###}); corectați dispoziția.");
            }
        }

        await store.SetStatusAsync(companyId, request.Id, [DeliveryOrderStatus.Draft], DeliveryOrderStatus.Released, request.RowVersion, context.UserId,
            cancellationToken).ConfigureAwait(false);
        await links.ActivateAsync(DeliveryOrderErrors.Ref(request.Id), cancellationToken).ConfigureAwait(false);
        var today = SalesDays.Today(time);
        await orders.SyncAsync(order.Lines.Select(l => l.SalesOrderId), today, cancellationToken).ConfigureAwait(false);

        // Propunerea FEFO linie cu linie, rezervata imediat, ca liniile urmatoare ale aceleiasi variante sa nu primeasca acelasi lot.
        var h = order.Header;
        foreach (var line in order.Lines)
        {
            var picks = new List<DeliveryPickWrite>();
            var left = line.QtyRequested;
            if (line.IsStockable && ledger.IsEnabled)
            {
                var proposal = await ledger.ProposeLotsAsync(new LotProposalRequest(companyId, h.WarehouseId, h.DepotId, line.ItemVariantId, line.QtyRequested,
                    line.PartnerId, h.PlannedDate, null), cancellationToken).ConfigureAwait(false);
                foreach (var lot in proposal)
                {
                    var take = Math.Min(lot.QtyBase, left);
                    if (take <= 0m)
                    {
                        break;
                    }

                    picks.Add(new DeliveryPickWrite(line.Id, lot.LotId, null, lot.LotCode, lot.ExpiryDate, take, null, null));
                    left -= take;
                }
            }

            if (left > 0m)
            {
                picks.Add(new DeliveryPickWrite(line.Id, null, null, null, null, left, null, null));
            }

            await store.WritePicksAsync(companyId, request.Id, [new DeliveryPickLineWrite(line.Id, null)], picks, null, context.UserId, cancellationToken)
                .ConfigureAwait(false);
            var current = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DeliveryOrderErrors.NotFound();
            await reservations.ReserveAsync(current, current.Picks.Where(p => p.LineId == line.Id), cancellationToken).ConfigureAwait(false);
        }

        var released = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DeliveryOrderErrors.NotFound();
        var lines = released.Lines.ToDictionary(l => l.Id);
        await outbox.EnqueueAsync(new DispozitieLivrareLansata(h.Id, h.Number, h.WarehouseId, h.PlannedDate,
            [.. released.Picks.Select(p => new DeliveryOrderEventPick(p.LineId, lines[p.LineId].SalesOrderLineId, lines[p.LineId].ItemVariantId, p.LotId,
                p.QtyProposed))])
        {
            CompanyId = companyId, CorrelationId = context.CorrelationId,
        }, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DeliveryOrder", h.Id, new { Released = true, Picks = released.Picks.Count });
        return new SalesDocumentSaved(h.Id, released.Header.RowVersion, []);
    }
}

internal sealed class WithdrawDeliveryOrderHandler(IDeliveryOrderStore store, PickReservations reservations, DeliveryOrderSync orders,
    IDocumentLinkService links, ICurrentContext context, IAuditScope audit, TimeProvider time) : ICommandHandler<WithdrawDeliveryOrder, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(WithdrawDeliveryOrder request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var order = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DeliveryOrderErrors.NotFound();
        DeliveryOrderChecks.EnsureStatus(order, "Se retrage în ciornă doar dispoziția lansată sau în pregătire.", DeliveryOrderStatus.Released,
            DeliveryOrderStatus.Picking);
        var rowVersion = await store.SetStatusAsync(companyId, request.Id, [DeliveryOrderStatus.Released, DeliveryOrderStatus.Picking],
            DeliveryOrderStatus.Draft, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        await reservations.ReleaseAsync(order.Picks.Select(p => p.Id), cancellationToken).ConfigureAwait(false);
        var dest = DeliveryOrderErrors.Ref(request.Id);
        await links.DeactivateAsync(dest, cancellationToken).ConfigureAwait(false);
        await links.ConsumeAsync(companyId, dest, order.Header.TransactionTypeId, DeliveryOrderLines.Links(order, l => l.QtyRequested), LinkState.Draft,
            cancellationToken).ConfigureAwait(false);
        await orders.SyncAsync(order.Lines.Select(l => l.SalesOrderId), SalesDays.Today(time), cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DeliveryOrder", request.Id, new { Withdrawn = true });
        return new SalesDocumentSaved(request.Id, rowVersion, []);
    }
}

internal sealed class CancelDeliveryOrderHandler(IDeliveryOrderStore store, PickReservations reservations, DeliveryOrderSync orders,
    IDocumentLinkService links, ICurrentContext context, IAuditScope audit, TimeProvider time) : ICommandHandler<CancelDeliveryOrder, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(CancelDeliveryOrder request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var order = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DeliveryOrderErrors.NotFound();
        DeliveryOrderChecks.EnsureStatus(order, "Dispoziția închisă sau anulată nu se mai anulează.", DeliveryOrderStatus.Draft, DeliveryOrderStatus.Released,
            DeliveryOrderStatus.Picking, DeliveryOrderStatus.Picked);
        if (order.Lines.Any(l => l.DeliveredQtyBase > 0m || l.DraftNoteQtyBase > 0m))
        {
            throw DeliveryOrderErrors.Locked("Dispoziția are deja avize; ștergeți sau stornați avizele înainte de anulare.");
        }

        var rowVersion = await store.SetStatusAsync(companyId, request.Id, [DeliveryOrderStatus.Draft, DeliveryOrderStatus.Released,
            DeliveryOrderStatus.Picking, DeliveryOrderStatus.Picked], DeliveryOrderStatus.Cancelled, request.RowVersion, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        await reservations.ReleaseAsync(order.Picks.Select(p => p.Id), cancellationToken).ConfigureAwait(false);
        await links.DeactivateAsync(DeliveryOrderErrors.Ref(request.Id), cancellationToken).ConfigureAwait(false);
        await orders.SyncAsync(order.Lines.Select(l => l.SalesOrderId), SalesDays.Today(time), cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DeliveryOrder", request.Id, new { Cancelled = true });
        return new SalesDocumentSaved(request.Id, rowVersion, []);
    }
}

internal sealed class RecordDeliveryOrderPickHandler(IDeliveryOrderStore store, PickReservations reservations, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<RecordDeliveryOrderPick, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(RecordDeliveryOrderPick request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var order = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DeliveryOrderErrors.NotFound();
        DeliveryOrderChecks.EnsureVersion(order, request.RowVersion);
        DeliveryOrderChecks.EnsureStatus(order, "Cantitățile se înregistrează pe o dispoziție lansată sau în pregătire.", DeliveryOrderStatus.Released,
            DeliveryOrderStatus.Picking);
        var writes = new List<DeliveryPickWrite>();
        var lineWrites = new List<DeliveryPickLineWrite>();
        foreach (var input in request.Lines)
        {
            if (order.Lines.All(l => l.Id != input.LineId))
            {
                throw SalesErrors.InvalidReference("O linie pregătită nu este a dispoziției.");
            }

            // Propunerile raman (cu cantitatea propusa); lotul luat in afara propunerii cere motivul (S4 3.5).
            var proposed = order.Picks.Where(p => p.LineId == input.LineId).ToList();
            var taken = input.Picks.GroupBy(p => (p.LotId, p.SerialId)).ToDictionary(g => g.Key, g => g.ToList());
            foreach (var pick in proposed)
            {
                var match = taken.GetValueOrDefault((pick.LotId, pick.SerialId));
                writes.Add(new DeliveryPickWrite(input.LineId, pick.LotId, pick.SerialId, pick.LotCode, pick.ExpiryDate, pick.QtyProposed,
                    match?.Sum(p => p.QtyPicked) ?? 0m, match?.Select(p => p.LotOverrideReason).FirstOrDefault(r => r is not null)));
            }

            foreach (var (key, group) in taken.Where(t => proposed.All(p => (p.LotId, p.SerialId) != t.Key)))
            {
                var reason = group.Select(p => p.LotOverrideReason).FirstOrDefault(r => r is not null);
                if (reason is null && key.LotId is not null && proposed.Any(p => p.LotId is not null))
                {
                    throw new ErpException(ErpErrorKind.Validation, "SALES_INVALID_DATA",
                        "Pentru un lot diferit de cel propus alegeți motivul (cererea clientului, lot deja pregătit, altul).");
                }

                var first = group[0];
                writes.Add(new DeliveryPickWrite(input.LineId, key.LotId, key.SerialId, first.LotCode, first.ExpiryDate, 0m, group.Sum(p => p.QtyPicked),
                    reason));
            }

            lineWrites.Add(new DeliveryPickLineWrite(input.LineId, input.DifferenceReasonId));
        }

        var oldPicks = order.Picks.Where(p => lineWrites.Any(l => l.LineId == p.LineId)).Select(p => p.Id).ToList();
        await store.WritePicksAsync(companyId, request.Id, lineWrites, writes, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        if (order.Header.Status == DeliveryOrderStatus.Released)
        {
            await store.SetStatusAsync(companyId, request.Id, [DeliveryOrderStatus.Released], DeliveryOrderStatus.Picking, null, context.UserId,
                cancellationToken).ConfigureAwait(false);
        }

        // Rezervarea se muta pe loturile luate: alegerile vechi ale liniilor se elibereaza, cele noi se rezerva.
        await reservations.ReleaseAsync(oldPicks, cancellationToken).ConfigureAwait(false);
        var current = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DeliveryOrderErrors.NotFound();
        await reservations.ReserveAsync(current, current.Picks.Where(p => lineWrites.Any(l => l.LineId == p.LineId)), cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DeliveryOrder", request.Id, new { Picked = lineWrites.Count });
        return new SalesDocumentSaved(request.Id, current.Header.RowVersion, []);
    }
}

internal sealed class CompleteDeliveryOrderPickingHandler(IDeliveryOrderStore store, DeliveryNoteBuilder builder, PickReservations reservations,
    DeliverySettingsReader settings, DeliveryOrderSync orders, IDocumentLinkService links, ICurrentContext context, IAuditScope audit, TimeProvider time,
    ISalesExceptionWriter? exceptions = null)
    : ICommandHandler<CompleteDeliveryOrderPicking, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(CompleteDeliveryOrderPicking request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var order = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DeliveryOrderErrors.NotFound();
        DeliveryOrderChecks.EnsureVersion(order, request.RowVersion);
        DeliveryOrderChecks.EnsureStatus(order, "Se încheie pregătirea unei dispoziții lansate sau în pregătire.", DeliveryOrderStatus.Released,
            DeliveryOrderStatus.Picking);

        // Alegerile neinregistrate (lista tiparita, PickingDocument = 1) se iau ca pregatite integral, pe lotul propus.
        var unrecorded = order.Lines.Where(l => order.Picks.Any(p => p.LineId == l.Id && p.QtyPicked is null)).ToList();
        if (unrecorded.Count > 0)
        {
            await store.WritePicksAsync(companyId, request.Id, [.. unrecorded.Select(l => new DeliveryPickLineWrite(l.Id, l.DifferenceReasonId))],
                [.. order.Picks.Where(p => unrecorded.Any(l => l.Id == p.LineId)).Select(p => new DeliveryPickWrite(p.LineId, p.LotId, p.SerialId, p.LotCode,
                    p.ExpiryDate, p.QtyProposed, p.QtyPicked ?? p.QtyProposed, p.LotOverrideReason))], request.RowVersion, context.UserId, cancellationToken)
                .ConfigureAwait(false);
            await reservations.ReleaseAsync(order.Picks.Where(p => unrecorded.Any(l => l.Id == p.LineId)).Select(p => p.Id), cancellationToken)
                .ConfigureAwait(false);
            order = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DeliveryOrderErrors.NotFound();
            await reservations.ReserveAsync(order, order.Picks.Where(p => unrecorded.Any(l => l.Id == p.LineId)), cancellationToken).ConfigureAwait(false);
        }

        var shorts = order.Lines.Where(l => l.QtyPicked < l.QtyRequested).ToList();
        if (shorts.FirstOrDefault(l => l.DifferenceReasonId is null) is { } missing)
        {
            throw DeliveryOrderErrors.DifferenceReason(
                $"Linia {missing.LineNo} ({missing.VariantCode}): pregătit {missing.QtyPicked:0.###} din {missing.QtyRequested:0.###}; alegeți motivul diferenței.");
        }

        // Versiunea se verifica din nou sub blocare: cantitatile citite mai sus dau legaturile si diferentele. Dupa scrierea alegerilor, versiunea cererii
        // nu mai e cea curenta, dar randul e deja blocat in aceasta tranzactie.
        var rowVersion = await store.SetStatusAsync(companyId, request.Id, [DeliveryOrderStatus.Released, DeliveryOrderStatus.Picking],
            DeliveryOrderStatus.Picked, unrecorded.Count == 0 ? request.RowVersion : null, context.UserId, cancellationToken).ConfigureAwait(false);
        var dest = DeliveryOrderErrors.Ref(request.Id);
        await links.DeactivateAsync(dest, cancellationToken).ConfigureAwait(false);
        var picked = DeliveryOrderLines.Links(order, l => l.QtyPicked);
        if (picked.Count > 0)
        {
            await links.ConsumeAsync(companyId, dest, order.Header.TransactionTypeId, picked, LinkState.Active, cancellationToken).ConfigureAwait(false);
        }

        // Restul nepregatit: ramane pe comanda (rezervat generic) sau se inchide cu motivul diferentei (V4 regula 4, decizia 3).
        var closed = new List<long>();
        if (shorts.Count > 0)
        {
            var action = (await settings.GetAsync(cancellationToken).ConfigureAwait(false)).ShortPickAction;
            var rows = await builder.OrderLinesAsync(shorts.Select(l => l.SalesOrderLineId), cancellationToken).ConfigureAwait(false);
            var toClose = shorts.Where(l => action == 2 || rows.FirstOrDefault(r => r.LineId == l.SalesOrderLineId) is { AllowPartialDelivery: false })
                .Select(l => new OrderLineRestClose(l.SalesOrderLineId, l.DifferenceReasonId!.Value)).ToList();
            if (toClose.Count > 0)
            {
                closed.AddRange(await store.CloseOrderRestAsync(companyId, toClose, context.UserId, cancellationToken).ConfigureAwait(false));
            }

            // Jurnalul de exceptii (V7 3.7): diferenta la pregatire, pe linia dispozitiei, cu motivul ales.
            if (exceptions is not null)
            {
                foreach (var l in shorts)
                {
                    await exceptions.WriteAsync(new SalesExceptionDto(companyId, SalesExceptionCodes.PickDifference, SalesDocumentTypes.DeliveryOrder, request.Id,
                        l.Id, l.PartnerId, null, null, System.Text.Json.JsonSerializer.Serialize(new
                        {
                            order.Header.Number, l.SalesOrderNumber, l.VariantCode, l.UomCode, l.QtyRequested, l.QtyPicked, Closed = closed.Contains(l.SalesOrderLineId),
                        }), context.UserId, context.UserId, string.Empty, l.DifferenceReasonId), cancellationToken).ConfigureAwait(false);
                }
            }
        }

        await orders.SyncAsync(order.Lines.Select(l => l.SalesOrderId), SalesDays.Today(time), cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DeliveryOrder", request.Id, new { Completed = true, Shorts = shorts.Count, ClosedOrderLines = closed });
        return new SalesDocumentSaved(request.Id, rowVersion, []);
    }
}

internal sealed class ReopenDeliveryOrderHandler(IDeliveryOrderStore store, DeliveryOrderSync orders, IDocumentLinkService links, ICurrentContext context,
    IAuditScope audit, TimeProvider time) : ICommandHandler<ReopenDeliveryOrder, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(ReopenDeliveryOrder request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var order = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DeliveryOrderErrors.NotFound();
        DeliveryOrderChecks.EnsureStatus(order, "Se redeschide doar dispoziția pregătită.", DeliveryOrderStatus.Picked);
        var rowVersion = await store.SetStatusAsync(companyId, request.Id, [DeliveryOrderStatus.Picked], DeliveryOrderStatus.Picking, request.RowVersion,
            context.UserId, cancellationToken).ConfigureAwait(false);

        // In pregatire, legaturile PREPARE tin din nou cerutul (lansat).
        var dest = DeliveryOrderErrors.Ref(request.Id);
        await links.DeactivateAsync(dest, cancellationToken).ConfigureAwait(false);
        await links.ConsumeAsync(companyId, dest, order.Header.TransactionTypeId, DeliveryOrderLines.Links(order, l => l.QtyRequested), LinkState.Active,
            cancellationToken).ConfigureAwait(false);
        await orders.SyncAsync(order.Lines.Select(l => l.SalesOrderId), SalesDays.Today(time), cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DeliveryOrder", request.Id, new { Reopened = true });
        return new SalesDocumentSaved(request.Id, rowVersion, []);
    }
}

internal sealed class GenerateDeliveryNotesFromOrderHandler(IDeliveryOrderStore store, IDeliveryNoteStore notes, DeliveryNoteBuilder builder,
    ITransactionTypeService transactions, IDocumentLinkService links, ICurrentContext context, IAuditScope audit, TimeProvider time)
    : ICommandHandler<GenerateDeliveryNotesFromOrder, IReadOnlyList<long>>
{
    public async Task<IReadOnlyList<long>> Handle(GenerateDeliveryNotesFromOrder request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var order = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DeliveryOrderErrors.NotFound();
        DeliveryOrderChecks.EnsureStatus(order, "Avizele se generează din dispoziția pregătită.", DeliveryOrderStatus.Picked);
        var visible = (await transactions.ListForUserAsync(companyId, SalesDocumentTypes.DeliveryNote, cancellationToken).ConfigureAwait(false))
            .Where(t => t.Behavior == DeliveryNoteBuilder.FromDeliveryOrderBehavior).ToList();
        var transaction = (request.TransactionTypeId is { } chosen ? visible.FirstOrDefault(t => t.Id == chosen) : visible.OrderByDescending(t => t.IsDefault).FirstOrDefault())
            ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_NO_ACTIVE_TRANSACTION", "Nu aveți o tranzacție activă de aviz din dispoziție.");

        var lines = order.Lines.Where(l => l.ToDeliverQtyBase > 0m).ToList();
        if (lines.Count == 0)
        {
            throw DeliveryOrderErrors.Locked("Tot ce s-a pregătit este deja pe avize.");
        }

        var date = request.DocDate ?? SalesDays.Today(time);
        var created = new List<long>();
        foreach (var stop in lines.GroupBy(l => (l.PartnerId, l.DeliveryPointId)))
        {
            var stopLines = stop.OrderBy(l => l.LineNo).ToList();
            var input = new SaveDeliveryNote(null, transaction.Id, date, stop.Key.PartnerId, stop.Key.DeliveryPointId, order.Header.WarehouseId, null, null,
                null, null, null, null, null, null, null, order.Header.PackagesCount, null, null, true, null,
                [.. stopLines.Select(l => new SalesDeliveryNoteLineInput(l.SalesOrderLineId, l.ItemVariantId, null, l.ToDeliverQtyBase, null, null, null, null))],
                null);
            var (save, rows) = await builder.BuildAsync(input, transaction, cancellationToken).ConfigureAwait(false);
            var lineByNo = stopLines.Select((l, i) => (No: (short)(i + 1), Line: l)).ToDictionary(x => x.No, x => x.Line);
            save = save with
            {
                DeliveryOrderId = order.Header.Id,
                GrossWeightKg = stopLines.Sum(l => l.QtyRequested == 0m ? 0m : Indicator.Round(l.GrossWeightKg * l.ToDeliverQtyBase / l.QtyRequested, 3)),
                Lines = [.. save.Lines.Select(l => l with { DeliveryOrderLineId = lineByNo[l.LineNo].Id, Lots = Lots(order, lineByNo[l.LineNo]) })],
            };
            var written = await notes.SaveAsync(companyId, save, context.UserId, cancellationToken).ConfigureAwait(false);
            var requests = DeliveryNoteBuilder.Links(save.Lines, written.LineIds, rows).Concat(save.Lines.Select(l => new LinkRequest(
                new SourceLineKey(SalesDocumentTypes.Module, SalesDocumentTypes.DeliveryOrder, order.Header.Id, l.DeliveryOrderLineId, SalesConsumptionGroups.Deliver),
                written.LineIds[l.LineNo], l.QtyBase, null, null))).ToList();
            await links.ConsumeAsync(companyId, DeliveryNoteErrors.Ref(written.Id), transaction.Id, requests, LinkState.Draft, cancellationToken)
                .ConfigureAwait(false);
            created.Add(written.Id);
        }

        audit.Describe("Sales.DeliveryOrder", order.Header.Id, new { Notes = created });
        return created;
    }

    /// <summary>Loturile avizului din alegerile pregatite ale liniei, fara ce a ajuns deja pe avize (validate, apoi cele in ciorna, in ordinea alegerilor).</summary>
    private static IReadOnlyList<DeliveryLotSave> Lots(DeliveryOrderDetail order, DeliveryOrderLineDto line)
    {
        var lots = new List<DeliveryLotSave>();
        var skip = line.DraftNoteQtyBase;
        foreach (var pick in order.Picks.Where(p => p.LineId == line.Id).OrderBy(p => p.Id))
        {
            var free = (pick.QtyPicked ?? 0m) - pick.DeliveredQtyBase;
            var skipped = Math.Min(Math.Max(free, 0m), skip);
            skip -= skipped;
            free -= skipped;
            if (free > 0m)
            {
                lots.Add(new DeliveryLotSave(pick.LotId, pick.SerialId, pick.LotCode, pick.ExpiryDate, free, pick.Id));
            }
        }

        return lots;
    }
}

/// <summary>
/// Dispozitia vazuta de avizele ei (V4 3.1, 3.3): avizul AV-DL nu depaseste ce s-a pregatit si n-a ajuns pe alte avize validate (52352); dupa ultimul aviz
/// validat, dispozitia se inchide si rezervarile ramase ale alegerilor se elibereaza.
/// </summary>
public sealed class DeliveryOrderClosing(IDeliveryOrderStore store, PickReservations reservations, ICurrentContext context)
{
    public async Task EnsureDeliverableAsync(long deliveryOrderId, SalesDeliveryNoteDetail note, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(note);
        var order = await store.GetAsync(context.CompanyId, deliveryOrderId, ct).ConfigureAwait(false) ?? throw DeliveryOrderErrors.NotFound();
        if (order.Header.Status != DeliveryOrderStatus.Picked)
        {
            throw DeliveryOrderErrors.Locked($"Dispoziția {order.Header.Number} nu este pregătită; avizul ei se validează după încheierea pregătirii.");
        }

        foreach (var group in note.Lines.Where(l => l.DeliveryOrderLineId is not null).GroupBy(l => l.DeliveryOrderLineId!.Value))
        {
            var line = order.Lines.FirstOrDefault(l => l.Id == group.Key) ?? throw SalesErrors.InvalidReference("O linie a avizului nu este a dispoziției.");
            if (group.Sum(l => l.QtyBase) > line.QtyPicked - line.DeliveredQtyBase)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_DELIVERY_OVER_PICKED",
                    $"Linia {line.LineNo} ({line.VariantCode}): avizul depășește cantitatea pregătită și încă nelivrată.");
            }
        }
    }

    public async Task CloseIfDeliveredAsync(long deliveryOrderId, CancellationToken ct)
    {
        var order = await store.GetAsync(context.CompanyId, deliveryOrderId, ct).ConfigureAwait(false);
        if (order is null || order.Header.Status != DeliveryOrderStatus.Picked || order.Lines.Any(l => l.DeliveredQtyBase < l.QtyPicked))
        {
            return;
        }

        await store.SetStatusAsync(context.CompanyId, deliveryOrderId, [DeliveryOrderStatus.Picked], DeliveryOrderStatus.Closed, null, context.UserId, ct)
            .ConfigureAwait(false);
        await reservations.ReleaseAsync(order.Picks.Select(p => p.Id), ct).ConfigureAwait(false);
    }
}
