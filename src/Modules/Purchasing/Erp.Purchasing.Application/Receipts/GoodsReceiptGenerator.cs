using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Receipts;

/// <summary>
/// Ce dă factura cu recepție NIR-ului ei (A5 4.3): cursul și, pe linie, cantitatea, valoarea și loturile. Cu alt curs sau cu alte rotunjiri, stocul ar intra la altă valoare
/// decât cea a facturii, iar diferența ar rămâne pe 408.
/// </summary>
public sealed record InvoicedReceipt(decimal ExchangeRate, DateOnly? ExchangeRateDate, IReadOnlyDictionary<long, InvoicedReceiptLine> Lines);

/// <summary><paramref name="Qty"/> și <paramref name="Tracking"/> sunt în unitatea liniei, <paramref name="QtyBase"/> în unitatea de bază, cum le ține factura.</summary>
public sealed record InvoicedReceiptLine(decimal Qty, decimal QtyBase, InvoicedValue Value, IReadOnlyList<ReceiptTrackingInput> Tracking);

/// <summary>
/// Generarea NIR-ului din surse (A4 4.2), comună asistentului (GenerateGoodsReceipt) și facturii cu recepție (FF-REC, A5 4.3): liniile comenzilor, avizelor sau facturilor alese,
/// câte un NIR pe gestiune, cu legăturile RECEIVE în ciornă. Rulează în tranzacția comenzii care îl cheamă (fără comenzi MediatR imbricate).
/// </summary>
public sealed class GoodsReceiptGenerator(IGoodsReceiptStore store, GoodsReceiptBuilder builder, ReceiptLinker linker, SourceStateRefresher refresher, IDocumentLinkService links,
    IPrecisionService precision, IPurchaseOrderStore orders, IWarehouseLookup warehouses, ReceiptDiscrepancyService discrepancies, IPurchaseSettingsProvider settingsProvider,
    ICurrentContext context, TimeProvider time)
{
    /// <param name="receiptDate">Data recepției; lipsa ei înseamnă data facturii sau azi, după <c>ReceiptDateRule</c> (A1 3.7).</param>
    /// <param name="warehouseId">Gestiunea; lipsa ei înseamnă cea propusă de surse.</param>
    /// <param name="invoiced">Factura cu recepție: marfa e recepționată la cantitatea facturată, deci numărarea oarbă nu se mai cere. Null la celelalte surse.</param>
    public async Task<IReadOnlyList<GoodsReceiptSaved>> GenerateAsync(int transactionTypeId, IReadOnlyList<GenerationPick> sourcePicks, DateOnly? receiptDate, int? warehouseId,
        InvoicedReceipt? invoiced, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourcePicks);
        var companyId = context.CompanyId;
        var transaction = await linker.TransactionAsync(transactionTypeId, cancellationToken).ConfigureAwait(false);
        var fromNote = transaction.Behavior == "GoodsReceipt.FromDeliveryNote";
        if (fromNote && sourcePicks.Any(p => p.SourceDocumentType == PurchaseDocumentTypes.PurchaseOrder))
        {
            throw ReceiptErrors.Reference("NIR-ul din aviz preia liniile avizului; comanda din spatele lor se leagă automat.");
        }

        var picks = sourcePicks.Where(p => p.SourceLineId is not null)
            .GroupBy(p => (p.SourceDocumentType, p.SourceDocumentId, SourceLineId: p.SourceLineId!.Value))
            .Select(g => (g.Key, Qty: g.Sum(p => p.Qty ?? 0m))).ToList();
        var rows = (await store.GetSourceLinesAsync(companyId, sourcePicks, cancellationToken).ConfigureAwait(false))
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

        var settings = await settingsProvider.GetAsync(companyId, cancellationToken).ConfigureAwait(false);
        // Serviciile (A4 4.9): implicit le consumă factura; cu ReceiveServicesOnReceipt se confirmă prestarea pe un NIR doar de servicii, separat de marfă.
        var services = chosen.Count(c => !c.Row.IsStockable);
        if (services > 0)
        {
            if (!settings.ReceiveServicesOnReceipt)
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
        // NIR-ul din factură (nu cel de import) ia data facturii când firma a ales-o (ReceiptDateRule 2, A1 3.7); din mai multe facturi, pe cea mai nouă.
        var date = receiptDate ?? (settings.ReceiptDateRule == 2 && transaction.Behavior == "GoodsReceipt.FromInvoice" ? chosen.Max(c => c.Row.SourceDate) : OrderDays.Today(time));
        var (rate, rateDate) = invoiced is null ? await builder.RateAsync(currency, date, cancellationToken).ConfigureAwait(false)
            : (invoiced.ExchangeRate, invoiced.ExchangeRateDate);
        var info = await precision.ResolveAsync(companyId, null, null, cancellationToken).ConfigureAwait(false);
        var data = await orders.LoadLineDataAsync(companyId, partnerId, [], cancellationToken).ConfigureAwait(false);
        var blind = invoiced is null
            && GoodsReceiptRules.IsBlind(transaction.DefaultsJson, (await store.GetRuleDataAsync(companyId, partnerId, cancellationToken).ConfigureAwait(false)).BlindReceipt);

        // Restul sursei primare la crearea NIR-ului (ExpectedQty), in UM de baza, inainte de legaturile acestui NIR.
        var primaryKeys = picks.Select(p => new SourceLineKey(PurchaseDocumentTypes.Module, p.Key.SourceDocumentType, p.Key.SourceDocumentId, p.Key.SourceLineId,
            transaction.ConsumptionGroup ?? PurchaseConsumptionGroups.Receive)).ToList();
        var available = (await links.GetAvailableAsync(primaryKeys, cancellationToken).ConfigureAwait(false))
            .ToDictionary(a => (a.Line.DocumentType, a.Line.DocumentId, a.Line.LineId!.Value), a => a.Available);

        var results = new List<GoodsReceiptSaved>();
        var allTouched = new List<(string, long)>();
        // Gestiunea NIR-ului: cea aleasa in asistent, altfel cea propusa de sursa (comanda sau avizul); comanda fara gestiune o cere in asistent.
        if (warehouseId is null && chosen.Any(c => c.Row.WarehouseId is null))
        {
            throw new ErpException(ErpErrorKind.Validation, PurchaseReceiptErrorCodes.ReceiptWarehouseInvalid, "Alegeți gestiunea în care intră marfa.");
        }

        foreach (var group in chosen.GroupBy(c => (warehouseId ?? c.Row.WarehouseId)!.Value))
        {
            await ReceiptWarehouses.EnsureUsableAsync(warehouses, context, group.Key, cancellationToken).ConfigureAwait(false);
            var note = group.Select(c => c.Row).FirstOrDefault(r => r.NoteId is not null);
            var invoice = group.Select(c => c.Row).FirstOrDefault(r => r.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice);
            var drafts = group.Select(c =>
            {
                var r = c.Row;
                if (invoiced is not null)
                {
                    return FromInvoice(r, invoiced.Lines[r.SourceLineId], data.VatPercents.GetValueOrDefault(r.VatRateId), info);
                }

                var qty = precision.RoundQuantity(c.Qty / r.UomFactor, info);
                var expected = precision.RoundQuantity(available.GetValueOrDefault((r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId)) / r.UomFactor, info);
                if (r.UnitPrice is null)
                {
                    throw ReceiptErrors.Invalid("O linie de aviz nu are preț nici pe aviz, nici pe comandă; completați prețul avizului.");
                }

                List<ReceiptTrackingInput> tracking = [];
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
            var header = new ReceiptHeaderDraft(null, transactionTypeId, partnerId, depot, group.Key, date, currency,
                note is not null ? SupplierDocKind.DeliveryNote : invoice is not null ? SupplierDocKind.Invoice : SupplierDocKind.None,
                (note ?? invoice)?.SupplierDocNo, (note ?? invoice)?.SupplierDocDate, null, null);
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
        return results;
    }

    /// <summary>
    /// Linia facturii cu recepție, primită întreagă. NIR-ul își socotește cantitatea de bază din cantitatea lui, iar factura o ține la zecimalele firmei (100 de bucăți sunt
    /// 8,333333 cutii de 12; 1,2344 kg devin 1,234): când unitatea facturii nu dă chiar cantitatea ei de bază, linia NIR-ului e în unitatea de bază.
    /// </summary>
    public static ReceiptLineDraft FromInvoice(ReceiptSourceLine source, InvoicedReceiptLine line, decimal vatPercent, PrecisionInfo info)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(line);
        var draft = new ReceiptLineDraft(null, source.ItemVariantId, source.UomId, source.UomFactor, line.Qty, line.Qty, line.Qty, 0m, source.UnitPrice!.Value, source.DiscountPct,
            source.VatRateId, vatPercent, source.CostCenterId, source.ProjectId, false, null, null, line.Tracking, Invoiced: line.Value);
        if (PrecisionRounding.Stored(line.Qty * source.UomFactor) == line.QtyBase)
        {
            return draft;
        }

        // Loturile care acoperă cantitatea facturii o acoperă și pe cea de bază: diferența de rotunjire stă pe ultimul.
        var tracking = line.Tracking.Select(t => t with { Qty = PrecisionRounding.Quantity(t.Qty * source.UomFactor, info) }).ToList();
        if (tracking.Count > 0 && line.Tracking.Sum(t => t.Qty) == line.Qty)
        {
            tracking[^1] = tracking[^1] with { Qty = line.QtyBase - tracking.SkipLast(1).Sum(t => t.Qty) };
        }

        return draft with
        {
            UomId = source.BaseUomId, UomFactor = 1m, DocQty = line.QtyBase, ExpectedQty = line.QtyBase, CountedQty = line.QtyBase,
            UnitPrice = PrecisionRounding.Stored(line.Value.NetAmount / line.QtyBase), DiscountPct = 0m, Tracking = tracking,
        };
    }
}
