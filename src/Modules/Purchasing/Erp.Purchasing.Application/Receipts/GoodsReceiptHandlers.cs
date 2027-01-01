using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Settings;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Receipts;

internal sealed class ListGoodsReceiptsHandler(IGoodsReceiptStore store, ReceiptWarehouseAccess access, ICurrentContext context)
    : IQueryHandler<ListGoodsReceipts, IReadOnlyList<GoodsReceiptRow>>
{
    public async Task<IReadOnlyList<GoodsReceiptRow>> Handle(ListGoodsReceipts request, CancellationToken cancellationToken)
    {
        // Doar NIR-urile gestiunilor permise utilizatorului (A4 8).
        var rows = await access.FilterAsync(await store.ListAsync(context.CompanyId, request.Status, request.PartnerId, request.WarehouseId, request.From, request.To,
            cancellationToken).ConfigureAwait(false), r => r.WarehouseId, cancellationToken).ConfigureAwait(false);
        // Recepția oarbă: cât NIR-ul e „În numărare”, valorile nu se văd fără dreptul de prețuri (A4 4.3 pasul 1).
        return context.HasPermission(PurchasingPermissions.PriceListView)
            ? rows
            : [.. rows.Select(r => r.Status == GoodsReceiptStatus.Counting ? r with { NetAmount = 0m, NetAmountRon = 0m, VatAmountRon = 0m } : r)];
    }
}

internal sealed class GetGoodsReceiptsTodayHandler(IGoodsReceiptStore store, ReceiptWarehouseAccess access, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetGoodsReceiptsToday, GoodsReceiptToday>
{
    public async Task<GoodsReceiptToday> Handle(GetGoodsReceiptsToday request, CancellationToken cancellationToken)
    {
        // Gestiunile nepermise se scot înaintea numărării (A4 8), ca indicatorii și „ultimele 10” să fie numai ale NIR-urilor pe care le vede utilizatorul.
        var warehouses = await access.FilterAsync(await store.GetWarehousesAsync(context.CompanyId, cancellationToken).ConfigureAwait(false), id => id,
            cancellationToken).ConfigureAwait(false);
        if (warehouses.Count == 0)
        {
            return GoodsReceiptToday.Empty;
        }

        // „Azi” e ziua României de pe server (NET-29), nu ziua trimisă de browser.
        var today = await store.GetTodayAsync(context.CompanyId, warehouses, RomaniaTime.Today(time), cancellationToken).ConfigureAwait(false);
        // Recepția oarbă: cât NIR-ul e „În numărare”, valorile nu se văd fără dreptul de prețuri (A4 4.3 pasul 1).
        return context.HasPermission(PurchasingPermissions.PriceListView)
            ? today
            : today with { Working = [.. today.Working.Select(r => r.Status == GoodsReceiptStatus.Counting ? r with { NetAmount = 0m, NetAmountRon = 0m, VatAmountRon = 0m } : r)] };
    }
}

internal sealed class GetGoodsReceiptHandler(IGoodsReceiptStore store, ReceiptWarehouseAccess access, ICurrentContext context) : IQueryHandler<GetGoodsReceipt, GoodsReceiptDetail>
{
    public async Task<GoodsReceiptDetail> Handle(GetGoodsReceipt request, CancellationToken cancellationToken)
    {
        var detail = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
        await access.EnsureAsync(detail.Header.WarehouseId, ReceiptErrors.NotFound, cancellationToken).ConfigureAwait(false);
        return GoodsReceiptRules.MaskForCounting(detail, context.HasPermission(PurchasingPermissions.PriceListView));
    }
}

internal sealed class GetReceivedNotInvoicedHandler(IGoodsReceiptStore store, ICurrentContext context) : IQueryHandler<GetReceivedNotInvoiced, IReadOnlyList<ReceivedNotInvoicedRow>>
{
    public Task<IReadOnlyList<ReceivedNotInvoicedRow>> Handle(GetReceivedNotInvoiced request, CancellationToken cancellationToken) =>
        store.GetReceivedNotInvoicedAsync(context.CompanyId, request.AsOf, cancellationToken);
}

/// <summary>Reia starea comenzilor și avizelor atinse de legăturile unui NIR (A3 4.7, A4 3.1), în tranzacția care le-a schimbat.</summary>
public sealed class SourceStateRefresher(IPurchaseOrderStore orders, ISupplierDeliveryNoteStore notes, IOutbox outbox, ICurrentContext context)
{
    /// <param name="closedByOrder">Cantitățile închise manual sau automat pe fiecare comandă, pentru motivul evenimentului ComandaFurnizorInchisa.</param>
    public async Task RefreshAsync(IEnumerable<(string DocumentType, long DocumentId)> touched, IReadOnlyDictionary<long, List<OrderClosedLine>>? closedByOrder, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var all = touched.Distinct().ToList();
        foreach (var orderId in all.Where(t => t.DocumentType == PurchaseDocumentTypes.PurchaseOrder).Select(t => t.DocumentId))
        {
            var refresh = await orders.RefreshStateAsync(companyId, orderId, context.UserId, ct).ConfigureAwait(false);
            if (refresh.NewStatus == PurchaseOrderStatus.Closed && refresh.OldStatus != PurchaseOrderStatus.Closed)
            {
                var detail = await orders.GetAsync(companyId, orderId, ct).ConfigureAwait(false);
                var closed = closedByOrder is not null && closedByOrder.TryGetValue(orderId, out var list) ? list : [];
                await outbox.EnqueueAsync(new ComandaFurnizorInchisa(orderId, detail?.Header.Number ?? string.Empty, (byte)(closed.Count == 0 ? 1 : 2), closed)
                    { CompanyId = companyId, CorrelationId = context.CorrelationId }, ct).ConfigureAwait(false);
            }
        }

        var noteIds = all.Where(t => t.DocumentType == PurchaseDocumentTypes.SupplierDeliveryNote).Select(t => t.DocumentId).ToList();
        if (noteIds.Count > 0)
        {
            await notes.RefreshStatesAsync(companyId, noteIds, context.UserId, ct).ConfigureAwait(false);
        }
    }
}

/// <summary>Încarcă datele de articol, TVA și preț pentru liniile unui NIR manual și le rezolvă în ciorne de linie (A4 3.3).</summary>
public sealed class ReceiptLineResolver(IPurchaseOrderStore orders, ISupplierPriceProvider prices, Invoices.AssetLineKinds kinds, ICurrentContext context)
{
    public async Task<IReadOnlyList<ReceiptLineDraft>> ResolveAsync(int partnerId, string currency, DateOnly date, IReadOnlyList<GoodsReceiptLineInput> inputs, GoodsReceiptDetail? existing,
        CancellationToken ct)
    {
        var existingLines = existing?.Lines.ToDictionary(l => l.Id) ?? [];
        var fresh = inputs.Where(l => l.Id is null).ToList();
        var data = await orders.LoadLineDataAsync(context.CompanyId, partnerId, [.. fresh.Select(l => new OrderItemKey(l.ItemVariantId, l.UomId)).Distinct()], ct).ConfigureAwait(false);
        var items = data.Items.ToDictionary(i => (i.ItemVariantId, i.RequestedUomId));
        var proposals = fresh.Count == 0
            ? new Dictionary<int, ProposedPrice?>()
            : (await prices.ProposeAsync(context.CompanyId, partnerId, date, currency,
                [.. fresh.Select(l => (l.ItemVariantId, items.TryGetValue((l.ItemVariantId, l.UomId), out var i) ? i.UomId : 0, l.CountedQty))], ct).ConfigureAwait(false))
                .ToDictionary(p => p.Key, p => p.Value);
        var vatPercents = data.VatPercents;

        var canEditPrice = context.HasPermission(PurchasingPermissions.ReceiptEditPrice);
        var drafts = new List<ReceiptLineDraft>();
        var freshIndex = 0;
        foreach (var input in inputs)
        {
            var refused = input.RefusedQty ?? 0m;
            if (input.Id is { } lineId)
            {
                if (!existingLines.TryGetValue(lineId, out var line))
                {
                    throw ReceiptErrors.Reference("O linie nu aparține acestui NIR.");
                }

                // Linia existentă își păstrează varianta, UM-ul și sursa; prețul diferit de cel al liniei cere Purch.Receipt.EditPrice (A4 8).
                var price = input.UnitPrice ?? line.UnitPrice;
                var discount = input.DiscountPct ?? line.DiscountPct;
                if ((price != line.UnitPrice || discount != line.DiscountPct) && !canEditPrice)
                {
                    throw PriceNotAllowed();
                }

                var vatRateId = input.VatRateId ?? line.VatRateId;
                var vatPercent = vatRateId == line.VatRateId ? line.VatPercent : vatPercents.TryGetValue(vatRateId, out var v) ? v : throw ReceiptErrors.Reference("Cota de TVA nu există.");
                drafts.Add(new ReceiptLineDraft(line.Id, line.ItemVariantId, line.UomId, line.UomFactor, line.DocQty, line.ExpectedQty, input.CountedQty, refused, price, discount,
                    vatRateId, vatPercent, input.CostCenterId ?? line.CostCenterId, input.ProjectId ?? line.ProjectId, input.CloseSourceRemainder, input.OverToleranceReason, input.Notes,
                    input.Tracking ?? [], input.NonStockAssetKind ?? line.NonStockAssetKind));
                continue;
            }

            if (!items.TryGetValue((input.ItemVariantId, input.UomId), out var item))
            {
                throw ReceiptErrors.Reference("O linie are o variantă de articol inexistentă.");
            }

            if (item.FactorToBase is not { } factor || factor <= 0m)
            {
                throw new ErpException(ErpErrorKind.Validation, "PURCH_UOM_NOT_IN_ITEM_SET", "O linie are o unitate de măsură care nu face parte din setul articolului.");
            }

            var proposed = proposals.GetValueOrDefault(freshIndex++);
            var unitPrice = input.UnitPrice ?? proposed?.UnitPrice;
            if (unitPrice is null)
            {
                throw ReceiptErrors.Invalid($"Articolul {item.VariantCode} nu are preț în lista furnizorului; introduceți prețul.");
            }

            // Bunul nestocabil recepționat ca mijloc fix (02.15 M2.4b): ales pe linie sau, pe NIR-ul în lei, propus din articol și prag; altfel e serviciu, confirmat pe factură.
            var assetKind = input.NonStockAssetKind ?? 0;
            if (!item.IsStockable && input.NonStockAssetKind is null && string.Equals(currency, "RON", StringComparison.Ordinal))
            {
                var unitValue = unitPrice.Value * (100m - (input.DiscountPct ?? proposed?.DiscountPct ?? 0m)) / 100m / factor;
                assetKind = await kinds.ProposeAsync(date, item.ItemId, unitValue, input.ProjectId, ct).ConfigureAwait(false) == 1 ? (byte)1 : (byte)0;
            }

            if (!item.IsStockable && assetKind != 1)
            {
                throw new ErpException(ErpErrorKind.Validation, PurchaseReceiptErrorCodes.ReceiptServiceNotAllowed,
                    $"Articolul {item.VariantCode} nu e stocabil; serviciile se confirmă pe factură.");
            }

            if (input.UnitPrice is { } typed && (proposed is null || PrecisionRounding.Stored(typed) != PrecisionRounding.Stored(proposed.UnitPrice)) && !canEditPrice)
            {
                throw PriceNotAllowed();
            }

            var rateId = input.VatRateId ?? item.VatRateId;
            var percent = rateId == item.VatRateId ? item.VatPercent : vatPercents.TryGetValue(rateId, out var p) ? p : throw ReceiptErrors.Reference("Cota de TVA nu există.");
            drafts.Add(new ReceiptLineDraft(null, input.ItemVariantId, item.UomId, factor, null, null, input.CountedQty, refused, unitPrice.Value, input.DiscountPct ?? proposed?.DiscountPct ?? 0m,
                rateId, percent, input.CostCenterId, input.ProjectId, input.CloseSourceRemainder, input.OverToleranceReason, input.Notes, input.Tracking ?? [], assetKind));
        }

        return drafts;
    }

    private static ErpException PriceNotAllowed() =>
        new(ErpErrorKind.Forbidden, "PURCH_RECEIPT_PRICE_NOT_ALLOWED", "Prețul diferit de cel al sursei sau al listei furnizorului cere dreptul Purch.Receipt.EditPrice.");
}

internal sealed class SaveGoodsReceiptHandler(IGoodsReceiptStore store, ReceiptLineResolver resolver, GoodsReceiptBuilder builder, ReceiptLinker linker, SourceStateRefresher refresher,
    IPurchaseOrderStore orders, IWarehouseLookup warehouses, ReceiptDiscrepancyService discrepancies, ITransactionTypeService transactions, Suppliers.SupplierBlockGuard blocks,
    ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveGoodsReceipt, GoodsReceiptSaved>
{
    public async Task<GoodsReceiptSaved> Handle(SaveGoodsReceipt request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        await ReceiptWarehouses.EnsureUsableAsync(warehouses, context, request.WarehouseId, cancellationToken).ConfigureAwait(false);
        await ReceiptWarehouses.EnsureDepotAsync(warehouses, companyId, request.DepotId, cancellationToken).ConfigureAwait(false);
        var existing = request.Id is { } id
            ? await store.GetAsync(companyId, id, cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound()
            : null;
        if (existing is not null)
        {
            await ReceiptWarehouses.EnsureUsableAsync(warehouses, context, existing.Header.WarehouseId, cancellationToken).ConfigureAwait(false);
        }

        if (existing is not null && existing.Header.Status is not (GoodsReceiptStatus.Draft or GoodsReceiptStatus.Counting))
        {
            throw ReceiptErrors.NotEditable();
        }

        TransactionTypeDto? transaction = null;
        if (existing is not null)
        {
            transaction = await linker.TransactionAsync(existing.Header.TransactionTypeId, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            // NIR nou fara surse: tranzactie manuala de NIR, a firmei si permisa rolurilor utilizatorului (Nucleu 3.6); fara alegere, implicita lui.
            transaction = await ManualTransactions.RequireAsync(transactions, companyId, request.TransactionTypeId, PurchaseDocumentTypes.GoodsReceipt,
                cancellationToken).ConfigureAwait(false);
            request = request with { TransactionTypeId = transaction.Id };
            // Fara comanda sau aviz in spate, NIR-ul ar ocoli blocarea: factura din NIR validat trece si de la furnizorul blocat (R148, R154).
            // Blocarea din firma o verifica procedura; ciorna existenta continua.
            await blocks.EnsureNotBlockedAsync(request.PartnerId, cancellationToken).ConfigureAwait(false);
        }

        var partnerId = existing?.Header.PartnerId ?? request.PartnerId;
        var currency = (existing?.Header.CurrencyCode ?? request.CurrencyCode ?? await DefaultCurrencyAsync(companyId, partnerId, cancellationToken).ConfigureAwait(false)).ToUpperInvariant();
        var docKind = request.DocKind ?? (existing?.Header.SupplierDocKind) ?? (string.IsNullOrWhiteSpace(request.SupplierDocNo) ? SupplierDocKind.None : SupplierDocKind.DeliveryNote);
        var drafts = await resolver.ResolveAsync(partnerId, currency, request.ReceiptDate, request.Lines, existing, cancellationToken).ConfigureAwait(false);
        var blind = existing?.Header.IsBlind
            ?? GoodsReceiptRules.IsBlind(transaction?.DefaultsJson, (await store.GetRuleDataAsync(companyId, partnerId, cancellationToken).ConfigureAwait(false)).BlindReceipt);

        // Cantitatea refuzată nu coboară sub ce au hotărât deja deciziile asupra diferențelor (A4 3.4); „deteriorat” calculat din refuzul însuși nu se socotește.
        var decided = (existing?.Discrepancies ?? []).Where(d => !(d.Kind == DiscrepancyKind.Damaged && d.IsAuto)).GroupBy(d => d.LineId)
            .ToDictionary(g => g.Key, g => GoodsReceiptRules.RefusedFrom(g, decimal.MaxValue));
        drafts = [.. drafts.Select(d => d.Id is { } lineId && decided.TryGetValue(lineId, out var floor) && floor > d.RefusedQty
            ? d with { RefusedQty = Math.Min(d.CountedQty, floor) } : d)];

        var (rate, rateDate) = await builder.RateAsync(currency, request.ReceiptDate, cancellationToken).ConfigureAwait(false);
        var save = await builder.BuildAsync(new ReceiptHeaderDraft(request.Id, request.TransactionTypeId, partnerId, request.DepotId, request.WarehouseId, request.ReceiptDate, currency,
            docKind, request.SupplierDocNo, request.SupplierDocDate, request.Notes, request.RowVersion), rate, rateDate, drafts, cancellationToken).ConfigureAwait(false);
        var written = await store.SaveAsync(companyId, save with { IsBlind = blind }, context.UserId, cancellationToken).ConfigureAwait(false);

        // Un NIR generat din surse isi reface legaturile in ciorna dupa noile cantitati acceptate (A4 4.2); unul manual nu are surse.
        if (transaction is { Mode: TransactionMode.FromSource })
        {
            var detail = await store.GetAsync(companyId, written.Id, cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
            var touched = await linker.SyncDraftAsync(detail, transaction, cancellationToken).ConfigureAwait(false);
            await refresher.RefreshAsync(touched, null, cancellationToken).ConfigureAwait(false);
        }

        // Diferențele se recalculează după fiecare salvare a unei ciorne; cât NIR-ul e „În numărare” ele nu există încă (A4 4.3).
        // Recalcularea poate rescrie cantitatea refuzată, deci versiunea întoarsă e cea de după ea.
        var counting = existing is null ? blind : existing.Header.Status == GoodsReceiptStatus.Counting;
        var version = written.RowVersion;
        if (!counting)
        {
            var saved = await store.GetAsync(companyId, written.Id, cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
            version = (await discrepancies.RefreshAsync(saved, cancellationToken).ConfigureAwait(false)).Header.RowVersion;
        }

        audit.Describe("Purch.GoodsReceipt", written.Id, new { Created = existing is null, Lines = save.Lines.Count, save.NetAmountRon, Blind = blind });
        return new GoodsReceiptSaved(written.Id, version, []);
    }

    private async Task<string> DefaultCurrencyAsync(int companyId, int partnerId, CancellationToken ct) =>
        (await orders.LoadLineDataAsync(companyId, partnerId, [], ct).ConfigureAwait(false)).Terms?.CurrencyCode ?? "RON";
}

internal sealed class GenerateGoodsReceiptHandler(GoodsReceiptGenerator generator, IAuditScope audit) : ICommandHandler<GenerateGoodsReceipt, IReadOnlyList<GoodsReceiptSaved>>
{
    public async Task<IReadOnlyList<GoodsReceiptSaved>> Handle(GenerateGoodsReceipt request, CancellationToken cancellationToken)
    {
        var results = await generator.GenerateAsync(request.TransactionTypeId, request.Picks, request.ReceiptDate, request.WarehouseId, null, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.GoodsReceipt", results[0].Id, new
        {
            Generated = true, Receipts = results.Count, Lines = request.Picks.Where(p => p.SourceLineId is not null)
                .Select(p => (p.SourceDocumentType, p.SourceDocumentId, p.SourceLineId)).Distinct().Count(),
        });
        return results;
    }
}

internal sealed class ValidateGoodsReceiptHandler(GoodsReceiptPosting posting, IAuditScope audit) : ICommandHandler<ValidateGoodsReceipt, GoodsReceiptValidated>
{
    public async Task<GoodsReceiptValidated> Handle(ValidateGoodsReceipt request, CancellationToken cancellationToken)
    {
        var receipt = await posting.ValidateAsync(request.Id, request.ConfirmNegativeMarkup, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.GoodsReceipt", receipt.Id, new { receipt.Number, receipt.NetAmountRon, receipt.VatAmountRon, Movements = receipt.StockMovementIds.Count });
        return receipt;
    }
}

internal sealed class CancelGoodsReceiptHandler(IGoodsReceiptStore store, IDocumentLinkService links, SourceStateRefresher refresher, ReceiptWarehouseAccess access,
    ICurrentContext context, IAuditScope audit) : ICommandHandler<CancelGoodsReceipt, bool>
{
    public async Task<bool> Handle(CancelGoodsReceipt request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var receipt = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
        await access.EnsureAsync(receipt.Header.WarehouseId, ReceiptErrors.NotFound, cancellationToken).ConfigureAwait(false);
        var sources = await store.GetSourcesAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false);
        await store.CancelAsync(companyId, request.Id, context.UserId, cancellationToken).ConfigureAwait(false);
        await links.DeactivateAsync(new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.GoodsReceipt, request.Id), cancellationToken).ConfigureAwait(false);
        await refresher.RefreshAsync(sources.Select(s => (s.SourceDocumentType, s.SourceDocumentId)), null, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.GoodsReceipt", request.Id, new { Cancelled = true });
        return true;
    }
}

/// <summary>
/// Stornarea NIR-ului (A4 4.10), într-o singură tranzacție (NET-07): NIR-ul de stornare cu număr din seria NIR, mișcările de stoc stornate la costul lor (IStockLedger.ReverseAsync),
/// legăturile liniilor stornate dezactivate, restul închis al surselor redeschis, starea comenzilor și avizelor reluată și evenimentul cu blocul contabil de semn opus.
/// Un NIR cu factură legată (53310), cu retur (53311) sau cu costul corectat de o reducere de preț validată (53325) nu se mai storneaza; fara Stocuri licentiat nu se
/// scrie nicio miscare.
/// </summary>
internal sealed class ReverseGoodsReceiptHandler(IGoodsReceiptStore store, IPurchaseDocumentLock documents, IDocumentLinkService links, IStockLedger ledger,
    INumberSeriesService numbers, SourceStateRefresher refresher, ReceiptWarehouseAccess access, IPeriodLock periods, IOutbox outbox, ICurrentContext context, TimeProvider time, IAuditScope audit)
    : ICommandHandler<ReverseGoodsReceipt, GoodsReceiptReversed>
{
    public async Task<GoodsReceiptReversed> Handle(ReverseGoodsReceipt request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        // NIR-ul blocat ca sursă: o factură nouă, un retur sau stornarea unei note de credit care îl ia din nou așteaptă până la commit (R210, A5 4.11).
        await documents.LockAsync(companyId, PurchaseDocumentTypes.GoodsReceipt, request.Id, cancellationToken).ConfigureAwait(false);
        var detail = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
        await access.EnsureAsync(detail.Header.WarehouseId, ReceiptErrors.NotFound, cancellationToken).ConfigureAwait(false);
        var h = detail.Header;
        if (h.Status != GoodsReceiptStatus.Validated || h.IsReversal)
        {
            throw ReceiptErrors.NotEditable();
        }

        var today = OrderDays.Today(time);
        var date = request.ReversalDate ?? today;
        await ReceiptPeriods.EnsureOpenAsync(periods, companyId, date, cancellationToken).ConfigureAwait(false);
        // Liniile de mijloc fix preluate în registru (02.15 M2.4b) sau rezervate de o ciornă: întâi se stornează sau se anulează intrarea (50046).
        var assetLines = detail.Lines.Where(l => l.NonStockAssetKind > 0 && (request.LineIds is null || request.LineIds.Contains(l.Id))).Select(l => l.Id).ToList();
        if (assetLines.Count > 0)
        {
            await links.EnsureSourceFreeAsync(new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.GoodsReceipt, h.Id), assetLines, cancellationToken)
                .ConfigureAwait(false);
        }

        var number = (await numbers.NextAsync(companyId, PurchaseDocumentTypes.GoodsReceipt, date, cancellationToken).ConfigureAwait(false)).Formatted;
        var written = await store.ReverseAsync(companyId, h.Id, request.LineIds, number, date, today, request.Reason, context.UserId, cancellationToken).ConfigureAwait(false);
        var pickedLines = written.LineMap.Keys.ToHashSet();

        // Mișcările de stoc ale rândurilor de urmărire stornate; rezultatul se leagă de rândurile NIR-ului de stornare, ca să se poată urmări până la mișcare.
        var movementIds = new List<long>();
        var tracking = detail.Tracking.Where(t => pickedLines.Contains(t.LineId) && t.StockMovementId is not null).ToList();
        if (ledger.IsEnabled && tracking.Count > 0)
        {
            var posted = await ledger.ReverseAsync(new StockReversalRequest(companyId, PurchaseDocumentTypes.Module, h.Id, [.. tracking.Select(t => t.Id)], date,
                PurchaseDocumentTypes.GoodsReceipt, written.Id, number) { SourceDocumentType = PurchaseDocumentTypes.GoodsReceipt }, cancellationToken).ConfigureAwait(false);
            var newOf = written.TrackingMap.ToDictionary(m => m.OldTrackingId, m => m.NewTrackingId);
            var oldOf = tracking.ToDictionary(t => t.Id);
            var rows = posted.Movements.Select(m => new ReceiptMovementRow(newOf[m.SourceLineId], m.MovementId, oldOf[m.SourceLineId].LotId, oldOf[m.SourceLineId].SerialId)).ToList();
            await store.SetMovementsAsync(companyId, rows, cancellationToken).ConfigureAwait(false);
            movementIds.AddRange(posted.Movements.Select(m => m.MovementId));
        }

        // Legăturile RECEIVE ale liniilor stornate se dezactivează, deci restul sursei crește la loc; restul închis (manual sau automat) la validare se redeschide.
        var sources = (await store.GetSourcesAsync(companyId, h.Id, cancellationToken).ConfigureAwait(false)).Where(s => pickedLines.Contains(s.DestLineId)).ToList();
        await links.DeactivateAsync(new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.GoodsReceipt, h.Id), cancellationToken, [.. pickedLines]).ConfigureAwait(false);
        foreach (var s in sources)
        {
            await links.ReopenLineAsync(new SourceLineKey(PurchaseDocumentTypes.Module, s.SourceDocumentType, s.SourceDocumentId, s.SourceLineId, PurchaseConsumptionGroups.Receive),
                cancellationToken).ConfigureAwait(false);
        }

        await refresher.RefreshAsync(sources.Select(s => (s.SourceDocumentType, s.SourceDocumentId)), null, cancellationToken).ConfigureAwait(false);

        var reversal = await store.GetAsync(companyId, written.Id, cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
        // Linia recepționată dintr-o factură nu a pus TVA pe 4428, deci stornarea ei nu are ce scoate. Dacă factura a eliberat-o între timp (nota „se refacturează” sau
        // stornarea internă; fără legătură activă), TVA-ul e pe 4428 din documentul acela și iese printr-o notă a lui (R218).
        var fromInvoice = sources.Where(s => s.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice).ToList();
        var accounting = GoodsReceiptRules.Accounting(reversal, number, ledger.IsEnabled, -1m, h.Id, fromInvoice.Select(s => written.LineMap[s.DestLineId]).ToHashSet());
        await outbox.EnqueueAsync(GoodsReceiptRules.ToReversalEvent(reversal, written.FullyReversed, accounting, companyId, context.CorrelationId), cancellationToken).ConfigureAwait(false);
        var released = fromInvoice.Where(s => s.ActiveQty == 0m).Select(s => s.DestLineId).ToHashSet();
        if (GoodsReceiptRules.UninvoicedVat(h.Id, h.Number!, h.PartnerId, reversal.Header.AccountingDate,
            detail.Lines.Where(l => released.Contains(l.Id)).Select(l => (l.Id, -l.VatAmountRon)), companyId, context.CorrelationId) is { } releasedVat)
        {
            await outbox.EnqueueAsync(releasedVat, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Purch.GoodsReceipt", h.Id, new { Reversal = number, written.FullyReversed, Lines = pickedLines.Count, request.Reason });
        return new GoodsReceiptReversed(written.Id, number, written.FullyReversed, movementIds, written.RowVersion);
    }
}
