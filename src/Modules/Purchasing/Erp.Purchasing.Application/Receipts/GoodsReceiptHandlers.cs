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

internal sealed class GenerateGoodsReceiptHandler(IGoodsReceiptStore store, GoodsReceiptBuilder builder, ReceiptLinker linker, SourceStateRefresher refresher, IDocumentLinkService links,
    IPrecisionService precision, IPurchaseOrderStore orders, IWarehouseLookup warehouses, ReceiptDiscrepancyService discrepancies, IPurchaseSettingsProvider settingsProvider,
    ICurrentContext context, TimeProvider time, IAuditScope audit)
    : ICommandHandler<GenerateGoodsReceipt, IReadOnlyList<GoodsReceiptSaved>>
{
    public async Task<IReadOnlyList<GoodsReceiptSaved>> Handle(GenerateGoodsReceipt request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var transaction = await linker.TransactionAsync(request.TransactionTypeId, cancellationToken).ConfigureAwait(false);
        var fromNote = transaction.Behavior == "GoodsReceipt.FromDeliveryNote";
        if (fromNote && request.Picks.Any(p => p.SourceDocumentType == PurchaseDocumentTypes.PurchaseOrder))
        {
            throw ReceiptErrors.Reference("NIR-ul din aviz preia liniile avizului; comanda din spatele lor se leagă automat.");
        }

        var picks = request.Picks.Where(p => p.SourceLineId is not null)
            .GroupBy(p => (p.SourceDocumentType, p.SourceDocumentId, SourceLineId: p.SourceLineId!.Value))
            .Select(g => (g.Key, Qty: g.Sum(p => p.Qty ?? 0m))).ToList();
        var rows = (await store.GetSourceLinesAsync(companyId, request.Picks, cancellationToken).ConfigureAwait(false))
            .ToDictionary(r => (r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId));
        if (picks.Count == 0 || picks.Any(p => !rows.ContainsKey(p.Key)))
        {
            throw ReceiptErrors.Reference("O linie sursă aleasă nu există în firma curentă.");
        }

        var chosen = picks.Select(p => (p.Qty, Row: rows[p.Key])).ToList();
        if (chosen.Any(c => c.Row.PartnerId != chosen[0].Row.PartnerId || c.Row.CurrencyCode.Trim() != chosen[0].Row.CurrencyCode.Trim()))
        {
            throw new ErpException(ErpErrorKind.Validation, PurchaseReceiptErrorCodes.ReceiptMixedSources, "NIR-ul preia surse ale unui singur furnizor și într-o singură monedă.");
        }

        // Serviciile (A4 4.9): implicit le consumă factura; cu ReceiveServicesOnReceipt se confirmă prestarea pe un NIR doar de servicii, separat de marfă.
        var services = chosen.Count(c => !c.Row.IsStockable);
        if (services > 0)
        {
            if (!(await settingsProvider.GetAsync(companyId, cancellationToken).ConfigureAwait(false)).ReceiveServicesOnReceipt)
            {
                throw new ErpException(ErpErrorKind.Validation, PurchaseReceiptErrorCodes.ReceiptServiceNotAllowed, "O linie aleasă e de serviciu; serviciile se confirmă pe factură.");
            }

            if (services != chosen.Count)
            {
                throw new ErpException(ErpErrorKind.Validation, PurchaseReceiptErrorCodes.ReceiptMixedSources,
                    "Confirmarea prestării (servicii) se face pe un NIR separat de marfă.");
            }
        }

        var partnerId = chosen[0].Row.PartnerId;
        var currency = chosen[0].Row.CurrencyCode.Trim().ToUpperInvariant();
        var receiptDate = request.ReceiptDate ?? OrderDays.Today(time);
        var (rate, rateDate) = await builder.RateAsync(currency, receiptDate, cancellationToken).ConfigureAwait(false);
        var info = await precision.ResolveAsync(companyId, null, null, cancellationToken).ConfigureAwait(false);
        var data = await orders.LoadLineDataAsync(companyId, partnerId, [], cancellationToken).ConfigureAwait(false);
        var blind = GoodsReceiptRules.IsBlind(transaction.DefaultsJson, (await store.GetRuleDataAsync(companyId, partnerId, cancellationToken).ConfigureAwait(false)).BlindReceipt);

        // Restul sursei primare la crearea NIR-ului (ExpectedQty), in UM de baza, inainte de legaturile acestui NIR.
        var primaryKeys = picks.Select(p => new SourceLineKey(PurchaseDocumentTypes.Module, p.Key.SourceDocumentType, p.Key.SourceDocumentId, p.Key.SourceLineId,
            transaction.ConsumptionGroup ?? PurchaseConsumptionGroups.Receive)).ToList();
        var available = (await links.GetAvailableAsync(primaryKeys, cancellationToken).ConfigureAwait(false))
            .ToDictionary(a => (a.Line.DocumentType, a.Line.DocumentId, a.Line.LineId!.Value), a => a.Available);

        var results = new List<GoodsReceiptSaved>();
        var allTouched = new List<(string, long)>();
        // Gestiunea NIR-ului: cea aleasa in asistent, altfel cea propusa de sursa (comanda sau avizul); comanda fara gestiune o cere in asistent.
        if (request.WarehouseId is null && chosen.Any(c => c.Row.WarehouseId is null))
        {
            throw new ErpException(ErpErrorKind.Validation, PurchaseReceiptErrorCodes.ReceiptWarehouseInvalid, "Alegeți gestiunea în care intră marfa.");
        }

        foreach (var group in chosen.GroupBy(c => (request.WarehouseId ?? c.Row.WarehouseId)!.Value))
        {
            await ReceiptWarehouses.EnsureUsableAsync(warehouses, context, group.Key, cancellationToken).ConfigureAwait(false);
            var note = group.Select(c => c.Row).FirstOrDefault(r => r.NoteId is not null);
            var drafts = group.Select(c =>
            {
                var r = c.Row;
                var qty = precision.RoundQuantity(c.Qty / r.UomFactor, info);
                var expected = precision.RoundQuantity(available.GetValueOrDefault((r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId)) / r.UomFactor, info);
                if (r.UnitPrice is null)
                {
                    throw ReceiptErrors.Invalid("O linie de aviz nu are preț nici pe aviz, nici pe comandă; completați prețul avizului.");
                }

                var tracking = new List<ReceiptTrackingInput>();
                if (r.DeclaredLotCode is not null || r.DeclaredExpiryDate is not null)
                {
                    tracking.Add(new ReceiptTrackingInput(1, qty, r.DeclaredLotCode, null, r.DeclaredExpiryDate, null, null));
                }

                // Recepția oarbă (A4 4.3): gestionarul numără singur, deci numărat și acceptat pornesc de la zero, iar lotul declarat pe aviz nu i se propune.
                var counted = blind ? 0m : qty;
                return new ReceiptLineDraft(null, r.ItemVariantId, r.UomId, r.UomFactor, qty, expected, counted, 0m, r.UnitPrice.Value, r.DiscountPct, r.VatRateId,
                    data.VatPercents.GetValueOrDefault(r.VatRateId), r.CostCenterId, r.ProjectId, false, null, null, blind ? [] : tracking);
            }).ToList();

            var depot = group.Select(c => c.Row.DepotId).FirstOrDefault(d => d is not null);
            var header = new ReceiptHeaderDraft(null, request.TransactionTypeId, partnerId, depot, group.Key, receiptDate, currency,
                note is null ? SupplierDocKind.None : SupplierDocKind.DeliveryNote, note?.SupplierDocNo, note?.SupplierDocDate, null, null);
            var save = await builder.BuildAsync(header, rate, rateDate, drafts, cancellationToken).ConfigureAwait(false);
            var written = await store.SaveAsync(companyId, save with { IsBlind = blind }, context.UserId, cancellationToken).ConfigureAwait(false);

            var sourceRows = new List<ReceiptLineSource>();
            foreach (var (c, i) in group.Select((c, i) => (c, i)))
            {
                var lineId = written.LineIds[i + 1];
                sourceRows.Add(new ReceiptLineSource(lineId, c.Row.SourceDocumentType, c.Row.SourceDocumentId, c.Row.SourceLineId));
                if (fromNote && c.Row.OrderLineId is { } orderLine && c.Row.OrderId is { } orderId)
                {
                    sourceRows.Add(new ReceiptLineSource(lineId, PurchaseDocumentTypes.PurchaseOrder, orderId, orderLine));
                }
            }

            await store.SetSourcesAsync(companyId, written.Id, sourceRows, cancellationToken).ConfigureAwait(false);
            var detail = await store.GetAsync(companyId, written.Id, cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
            allTouched.AddRange(await linker.SyncDraftAsync(detail, transaction, cancellationToken).ConfigureAwait(false));
            var version = written.RowVersion;
            if (!blind)
            {
                version = (await discrepancies.RefreshAsync(detail, cancellationToken).ConfigureAwait(false)).Header.RowVersion;
            }

            results.Add(new GoodsReceiptSaved(written.Id, version, []));
        }

        await refresher.RefreshAsync(allTouched, null, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.GoodsReceipt", results[0].Id, new { Generated = true, Receipts = results.Count, Lines = picks.Count });
        return results;
    }
}

internal sealed class ValidateGoodsReceiptHandler(IGoodsReceiptStore store, SourceStateRefresher refresher, IDocumentLinkService links, IStockLedger ledger,
    INumberSeriesService numbers, IPurchaseSettingsProvider settingsProvider, IWarehouseLookup warehouses, IOutbox outbox, ReceiptDiscrepancyService discrepancies,
    IReceiptCommitteeStore committees, IEnumerable<IStockPolicyProvider> policies, IPeriodLock periods, ReceiptRetailService retail,
    Import.ImportReceiptCosts importCosts, IPurchaseExceptionWriter exceptions, ICurrentContext context, TimeProvider time, IAuditScope audit)
    : ICommandHandler<ValidateGoodsReceipt, GoodsReceiptValidated>
{
    private const string MovementType = "RECEIPT_PURCHASE";

    public async Task<GoodsReceiptValidated> Handle(ValidateGoodsReceipt request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var detail = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
        var h = detail.Header;
        if (h.Status == GoodsReceiptStatus.Counting)
        {
            throw new ErpException(ErpErrorKind.Conflict, PurchaseReceiptErrorCodes.ReceiptCountNotFinished, "Numărarea NIR-ului nu e încheiată; închideți numărarea înainte de validare.");
        }

        if (h.Status != GoodsReceiptStatus.Draft)
        {
            throw ReceiptErrors.NotEditable();
        }

        // Diferențele se recalculează chiar înainte de verificări, ca decizia să se ia pe cifrele de acum (A4 4.5).
        detail = await discrepancies.RefreshAsync(detail, cancellationToken).ConfigureAwait(false);
        h = detail.Header;
        var report = await CheckReceiptRulesAsync(detail, cancellationToken).ConfigureAwait(false);

        await ReceiptWarehouses.EnsureUsableAsync(warehouses, context, h.WarehouseId, cancellationToken).ConfigureAwait(false);
        if (h.SupplierDocKind == SupplierDocKind.None && !context.HasPermission(PurchasingPermissions.ReceiptNoSupplierDoc))
        {
            throw new ErpException(ErpErrorKind.Forbidden, "PURCH_RECEIPT_NO_SUPPLIER_DOC",
                "NIR-ul fără document al furnizorului cere dreptul Purch.Receipt.NoSupplierDoc; completați avizul sau factura furnizorului.");
        }

        if (h.CurrencyCode != "RON" && h.ExchangeRateDate is null)
        {
            throw new ErpException(ErpErrorKind.Conflict, PurchaseReceiptErrorCodes.ReceiptExchangeRateMissing, "NIR-ul în valută nu are curs BNR la data recepției.");
        }

        // Luna închisă se refuză aici, nu doar în Stocuri: fără Stocuri licențiate nu se scrie nicio mișcare (A4 4.12), iar nota ar ajunge târziu la contare.
        await ReceiptPeriods.EnsureOpenAsync(periods, companyId, h.AccountingDate, cancellationToken).ConfigureAwait(false);
        // Gestiunea la preț cu amănuntul (A4 4.8): adaosul negativ nu blochează, dar cere confirmarea explicită; prețul lipsă îl refuză Stocurile (54008).
        var retailView = await retail.ComputeAsync(detail, cancellationToken).ConfigureAwait(false);
        if (retailView.IsRetail && !request.ConfirmNegativeMarkup && retailView.Lines.Any(l => !l.MissingPrice && l.Markup < 0m))
        {
            throw new ErpException(ErpErrorKind.Conflict, ReceiptRetailRules.NegativeMarkup,
                "O linie are adaosul negativ (prețul de vânzare fără TVA sub cost); confirmați validarea sau corectați prețul.");
        }

        // NIR-ul de import (A6 4.4): costul unitar din componente, DVI-ul validat (53654), diferența de curs de închis la contare.
        var importFx = await importCosts.PrepareAsync(h.Id, cancellationToken).ConfigureAwait(false);
        if (importFx is not null)
        {
            detail = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
        }

        var number = (await numbers.NextAsync(companyId, PurchaseDocumentTypes.GoodsReceipt, h.ReceiptDate, cancellationToken).ConfigureAwait(false)).Formatted;
        await store.ValidateAsync(companyId, h.Id, number, OrderDays.Today(time), context.UserId, cancellationToken).ConfigureAwait(false);
        if (report is not null)
        {
            var reportNumber = (await numbers.NextAsync(companyId, PurchaseDocumentTypes.ReceiptReport, report.ReportDate, cancellationToken).ConfigureAwait(false)).Formatted;
            await committees.SetReportNumberAsync(companyId, h.Id, reportNumber, cancellationToken).ConfigureAwait(false);
        }

        var movementIds = await PostStockAsync(detail, number, cancellationToken).ConfigureAwait(false);

        var dest = new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.GoodsReceipt, h.Id);
        await links.ActivateAsync(dest, cancellationToken).ConfigureAwait(false);
        var sources = await store.GetSourcesAsync(companyId, h.Id, cancellationToken).ConfigureAwait(false);
        await RecordOverReceiptsAsync(detail, sources, cancellationToken).ConfigureAwait(false);
        var closedByOrder = await CloseRemaindersAsync(detail, sources, cancellationToken).ConfigureAwait(false);
        await refresher.RefreshAsync(sources.Select(s => (s.SourceDocumentType, s.SourceDocumentId)), closedByOrder, cancellationToken).ConfigureAwait(false);

        var validated = await store.GetAsync(companyId, h.Id, cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
        var accounting = Import.ImportReceiptCosts.WithFx(GoodsReceiptRules.Accounting(validated, number, ledger.IsEnabled), validated, number, importFx ?? 0m);
        await outbox.EnqueueAsync(GoodsReceiptRules.ToEvent(validated, number, accounting, companyId, context.CorrelationId), cancellationToken).ConfigureAwait(false);

        audit.Describe("Purch.GoodsReceipt", h.Id, new { Number = number, validated.Header.NetAmountRon, validated.Header.VatAmountRon, Movements = movementIds.Count });
        return new GoodsReceiptValidated(h.Id, number, GoodsReceiptStatus.Validated, validated.Header.NetAmountRon, validated.Header.VatAmountRon, movementIds, validated.Header.RowVersion);
    }

    /// <summary>
    /// Verificările de recepție ale validării (A4 4.6 pasul 1): urmărirea după modul articolului (53304), termenul scurt acceptat (53312), diferențele fără motiv (53306) și comisia
    /// cu procesul-verbal (53307). Întoarce procesul-verbal al NIR-ului, dacă există, ca să primească numărul din seria PVR.
    /// </summary>
    private async Task<ReceiptReportDto?> CheckReceiptRulesAsync(GoodsReceiptDetail detail, CancellationToken ct)
    {
        var h = detail.Header;
        if (ledger.IsEnabled && policies.FirstOrDefault() is { } provider)
        {
            var accepted = detail.Lines.Where(l => l.AcceptedQty > 0m && l.IsStockable).ToList();
            var policy = await provider.GetManyAsync(h.WarehouseId, [.. accepted.Select(l => l.ItemVariantId).Distinct()], ct).ConfigureAwait(false);
            var tracking = detail.Tracking.ToLookup(t => t.LineId);
            foreach (var line in accepted)
            {
                if (policy.TryGetValue(line.ItemVariantId, out var p) && GoodsReceiptRules.TrackingProblem(p.Tracking, line.VariantCode, [.. tracking[line.Id]]) is { } problem)
                {
                    throw new ErpException(ErpErrorKind.Validation, PurchaseReceiptErrorCodes.ReceiptTrackingIncomplete, problem);
                }
            }
        }

        var rows = detail.Discrepancies ?? [];
        if (rows.Any(r => r.Kind == DiscrepancyKind.ShortShelfLife && r.Decision == DiscrepancyDecision.Accepted) && !context.HasPermission(PurchasingPermissions.ReceiptAcceptShortShelfLife))
        {
            throw new ErpException(ErpErrorKind.Conflict, PurchaseReceiptErrorCodes.ReceiptShelfLifeShort,
                "Un lot are termenul rămas sub pragul setat; acceptarea cere dreptul Purch.Receipt.AcceptShortShelfLife.");
        }

        if (rows.Any(r => GoodsReceiptRules.NeedsReason(r.Kind, r.Decision, r.IsAuto) && r.ReasonId is null && string.IsNullOrWhiteSpace(r.Notes)))
        {
            throw new ErpException(ErpErrorKind.Conflict, PurchaseReceiptErrorCodes.ReceiptDiscrepancyUndecided, "O diferență cere un motiv (nomenclatorul sau o notă).");
        }

        var rule = await store.GetRuleDataAsync(context.CompanyId, h.PartnerId, ct).ConfigureAwait(false);
        var report = await committees.GetReportAsync(context.CompanyId, h.Id, ct).ConfigureAwait(false);
        if (GoodsReceiptRules.CommitteeRequired(rule.ReceiptCommitteeMode, rule.ReceiptCommitteeAboveRon, h.NetAmountRon, rows))
        {
            var committee = await committees.GetCommitteeAsync(context.CompanyId, h.WarehouseId, ct).ConfigureAwait(false);
            if (report is null || !GoodsReceiptRules.CommitteeQuorum(report.Members, committee))
            {
                throw new ErpException(ErpErrorKind.Conflict, PurchaseReceiptErrorCodes.ReceiptCommitteeRequired,
                    "Diferențele cer comisie de recepție: procesul-verbal trebuie să aibă cel puțin doi membri ai comisiei gestiunii, dintre care președintele ei.");
            }
        }

        return report;
    }

    /// <summary>Miscarile RECEIPT_PURCHASE, cate una pe rand de urmarire; fara Stocuri licentiat nu se scrie nimic (A4 4.12).</summary>
    private async Task<IReadOnlyList<long>> PostStockAsync(GoodsReceiptDetail detail, string number, CancellationToken ct)
    {
        var h = detail.Header;
        var tracking = detail.Tracking.ToLookup(t => t.LineId);
        var lines = new List<StockMovementRequest>();
        // Liniile de servicii (confirmarea prestării, A4 4.9) nu mișcă stocul.
        foreach (var line in detail.Lines.Where(l => l.AcceptedQty > 0m && l.IsStockable))
        {
            foreach (var t in tracking[line.Id])
            {
                lines.Add(new StockMovementRequest(t.Id, 1, MovementType, h.DepotId, h.WarehouseId, line.ItemVariantId, t.QtyBase, line.UnitCostRon, null, t.LotCode, t.ExpiryDate, null,
                    line.CostCenterId, line.ProjectId, null) { ProductionDate = t.ProductionDate, NewSerialNo = t.SerialNo });
            }
        }

        if (!ledger.IsEnabled || lines.Count == 0)
        {
            return [];
        }

        var posted = await ledger.PostAsync(new StockPostingRequest(context.CompanyId, PurchaseDocumentTypes.Module, PurchaseDocumentTypes.GoodsReceipt, h.Id, number, h.ReceiptDate,
            h.ReceiptDate, h.PartnerId, false, lines), ct).ConfigureAwait(false);

        var variantOf = detail.Lines.ToDictionary(l => l.Id, l => l.ItemVariantId);
        var rows = new List<ReceiptMovementRow>();
        foreach (var movement in posted.Movements)
        {
            var t = detail.Tracking.Single(x => x.Id == movement.SourceLineId);
            var lot = t.LotCode is null ? null : await ledger.FindLotAsync(context.CompanyId, variantOf[t.LineId], t.LotCode, t.ExpiryDate, ct).ConfigureAwait(false);
            var serial = t.SerialNo is null ? null : await ledger.FindSerialAsync(variantOf[t.LineId], t.SerialNo, ct).ConfigureAwait(false);
            rows.Add(new ReceiptMovementRow(t.Id, movement.MovementId, lot?.LotId, serial?.SerialId));
        }

        await store.SetMovementsAsync(context.CompanyId, rows, ct).ConfigureAwait(false);
        return [.. posted.Movements.Select(m => m.MovementId)];
    }

    /// <summary>
    /// Inchiderea restului liniilor sursa dupa activarea legaturilor (A4 4.6 pasul 4): explicit, pe liniile marcate (cere Purch.Order.Manage), sau automat sub
    /// UnderDeliveryAutoClosePct pe liniile de comanda. Intoarce cantitatile inchise pe comanda, pentru evenimentul de inchidere.
    /// </summary>
    /// <summary>
    /// Recepția peste sursă (A7 3.5, `RECEIVE`): după activarea legăturilor, ce depășește cantitatea sursei (comandă sau aviz) e o excepție aprobată de cine validează,
    /// în toleranța tranzacției sau peste ea, cu motivul liniei. Plusul se atribuie liniilor NIR-ului în ordine, cel mult cantitatea fiecăreia.
    /// </summary>
    private async Task RecordOverReceiptsAsync(GoodsReceiptDetail detail, IReadOnlyList<ReceiptSourceRow> sources, CancellationToken ct)
    {
        if (sources.Count == 0)
        {
            return;
        }

        var h = detail.Header;
        SourceLineKey Key(ReceiptSourceRow s) => new(PurchaseDocumentTypes.Module, s.SourceDocumentType, s.SourceDocumentId, s.SourceLineId, PurchaseConsumptionGroups.Receive);
        var over = (await links.GetAvailableAsync([.. sources.Select(Key).Distinct()], ct).ConfigureAwait(false))
            .Where(a => a.Consumed > a.Total).ToDictionary(a => a.Line, a => (a.Total, a.Consumed, Left: a.Consumed - a.Total));
        var lines = detail.Lines.ToDictionary(l => l.Id);
        foreach (var source in sources)
        {
            var key = Key(source);
            if (!over.TryGetValue(key, out var o) || o.Left <= 0m || !lines.TryGetValue(source.DestLineId, out var line))
            {
                continue;
            }

            var qty = Math.Min(o.Left, line.AcceptedQtyBase);
            if (qty <= 0m)
            {
                continue;
            }

            over[key] = o with { Left = o.Left - qty };
            var details = System.Text.Json.JsonSerializer.Serialize(new { source.SourceDocumentType, source.SourceDocumentId, source.SourceLineId, SourceQty = o.Total,
                ReceivedQty = o.Consumed, OverQty = qty, line.VariantCode });
            await exceptions.WriteAsync(new PurchaseExceptionDto(context.CompanyId, PurchaseExceptionCodes.ReceiptOverTolerance, PurchaseDocumentTypes.GoodsReceipt, h.Id,
                line.Id, h.PartnerId, null, details, h.CreatedBy, context.UserId,
                string.IsNullOrWhiteSpace(line.OverToleranceReason) ? "Recepție peste comandă, în toleranța tranzacției" : line.OverToleranceReason.Trim()), ct)
                .ConfigureAwait(false);
        }
    }

    private async Task<IReadOnlyDictionary<long, List<OrderClosedLine>>> CloseRemaindersAsync(GoodsReceiptDetail detail, IReadOnlyList<ReceiptSourceRow> sources, CancellationToken ct)
    {
        var closed = new Dictionary<long, List<OrderClosedLine>>();
        if (sources.Count == 0)
        {
            return closed;
        }

        var settings = await settingsProvider.GetAsync(context.CompanyId, ct).ConfigureAwait(false);
        var lines = detail.Lines.ToDictionary(l => l.Id);
        var keys = sources.Select(s => new SourceLineKey(PurchaseDocumentTypes.Module, s.SourceDocumentType, s.SourceDocumentId, s.SourceLineId, PurchaseConsumptionGroups.Receive))
            .Distinct().ToList();
        var available = (await links.GetAvailableAsync(keys, ct).ConfigureAwait(false)).ToDictionary(a => (a.Line.DocumentType, a.Line.LineId!.Value));
        foreach (var s in sources)
        {
            var a = available[(s.SourceDocumentType, s.SourceLineId)];
            if (a.Available <= 0m)
            {
                continue;
            }

            var line = lines[s.DestLineId];
            var isOrder = s.SourceDocumentType == PurchaseDocumentTypes.PurchaseOrder;
            var explicitClose = line.CloseSourceRemainder;
            var auto = isOrder && GoodsReceiptRules.ShouldAutoClose(a.Available, a.Total, settings.UnderDeliveryAutoClosePct);
            if (!explicitClose && !auto)
            {
                continue;
            }

            if (explicitClose && isOrder && !context.HasPermission(PurchasingPermissions.OrderManage))
            {
                throw new ErpException(ErpErrorKind.Forbidden, "PURCH_ORDER_CLOSE_NOT_ALLOWED", "Închiderea restului liniei de comandă la recepție cere dreptul Purch.Order.Manage.");
            }

            await links.CloseLineAsync(a.Line, a.Available, explicitClose ? "Rest închis la recepție" : "Rest închis automat sub pragul de livrare incompletă", ct).ConfigureAwait(false);
            if (isOrder)
            {
                if (!closed.TryGetValue(s.SourceDocumentId, out var list))
                {
                    closed[s.SourceDocumentId] = list = [];
                }

                list.Add(new OrderClosedLine(line.ItemVariantId, a.Available));
            }
        }

        return closed;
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
