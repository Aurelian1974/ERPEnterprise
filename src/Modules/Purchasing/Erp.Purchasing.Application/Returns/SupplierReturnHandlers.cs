using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Returns;

internal sealed class ListSupplierReturnsHandler(ISupplierReturnStore store, ReceiptWarehouseAccess access, ICurrentContext context)
    : IQueryHandler<ListSupplierReturns, IReadOnlyList<SupplierReturnRow>>
{
    public async Task<IReadOnlyList<SupplierReturnRow>> Handle(ListSupplierReturns request, CancellationToken cancellationToken) =>
        await access.FilterAsync(await store.ListAsync(context.CompanyId, request.Status, request.PartnerId, request.ReceiptId, cancellationToken).ConfigureAwait(false),
            r => r.WarehouseId, cancellationToken).ConfigureAwait(false);
}

internal sealed class GetSupplierReturnHandler(ISupplierReturnStore store, ReceiptWarehouseAccess access, ICurrentContext context)
    : IQueryHandler<GetSupplierReturn, SupplierReturnDetail>
{
    public async Task<SupplierReturnDetail> Handle(GetSupplierReturn request, CancellationToken cancellationToken)
    {
        var detail = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ReturnErrors.NotFound();
        await access.EnsureAsync(detail.Header.WarehouseId, ReturnErrors.NotFound, cancellationToken).ConfigureAwait(false);
        return detail;
    }
}

/// <summary>Liniile returului calculate din NIR sau introduse (SP-13): cantitatea în UM-ul liniei, valorile rotunjite prin IPrecisionService, costul impus din NIR.</summary>
public sealed class SupplierReturnBuilder(ISupplierReturnStore store, IPurchaseOrderStore orders, IPrecisionService precision, ICurrentContext context)
{
    /// <summary>Cât se pot aduna rotunjirile la șase zecimale ale loturilor și ale retururilor unei linii (până la zece unități ale ultimei zecimale).</summary>
    private const decimal RoundingSlack = 0.00001m;

    /// <summary>Împarte cantitatea aleasă dintr-o linie de NIR pe loturile ei, în ordine, din ce n-a fost încă returnat; ce nu încape e 53318.</summary>
    public static IReadOnlyList<(ReturnReceiptLine Row, decimal QtyBase)> Allocate(IReadOnlyList<ReturnReceiptLine> rows, long lineId, decimal qtyBase)
    {
        var parts = new List<(ReturnReceiptLine, decimal)>();
        var left = qtyBase;
        foreach (var row in rows.Where(r => r.LineId == lineId).OrderBy(r => r.Seq))
        {
            var free = row.TrackingQtyBase - row.ReturnedBase;
            if (left <= 0m || free <= 0m)
            {
                continue;
            }

            var take = Math.Min(free, left);
            parts.Add((row, take));
            left -= take;
        }

        if (left > 0m)
        {
            throw ReturnErrors.TrackingMismatch("Cantitatea de returnat depășește ce a rămas nereturnat din loturile liniei de NIR.");
        }

        return parts;
    }

    /// <summary>
    /// Cantitatea aleasă în UM-ul liniei de NIR, în UM de bază, la scara coloanei (decimal(19,6)), ca în NIR (AcceptedQtyBase, QtyBase din urmărire);
    /// politica de precizie a firmei are mai puține zecimale și ar face returul integral mai mare sau mai mic decât ce a intrat.
    /// </summary>
    public static decimal ToBase(ReturnReceiptLine row, decimal qty) => PrecisionRounding.Stored(qty * row.UomFactor);

    /// <summary>
    /// Cantitatea de bază a unei cereri: chiar restul, când conversia diferă de el numai prin rotunjirile de la a șasea zecimală, altfel conversia. Restul poartă aceste
    /// diferențe (ultimul lot al liniei, retururile anterioare); fără el, un retur integral ar fi refuzat sau ar lăsa 0,000001 în stoc.
    /// </summary>
    public static decimal ToBase(ReturnReceiptLine row, decimal qty, decimal left)
    {
        var converted = ToBase(row, qty);
        return left > 0m && Math.Abs(converted - left) <= RoundingSlack ? left : converted;
    }

    public async Task<ReturnLineSave> FromReceiptAsync(short lineNumber, ReturnReceiptLine row, decimal qtyBase, CancellationToken ct)
    {
        var info = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        var qty = precision.RoundQuantity(qtyBase / row.UomFactor, info);
        var net = precision.RoundAmount(qty * row.UnitPrice * (1m - (row.DiscountPct / 100m)), info);
        var netRon = row.CurrencyCode == "RON" ? net : precision.RoundAmount(net * row.ExchangeRate, info);
        var vatRon = precision.RoundAmount(netRon * row.VatPercent / 100m, info);
        return new ReturnLineSave(lineNumber, row.ItemVariantId, row.UomId, row.UomFactor, qty, qtyBase, row.LotId, row.LotCode, row.SerialId, row.SerialNo, row.LineId,
            row.TrackingId, row.UnitPrice, row.DiscountPct, row.VatRateId, net, netRon, vatRon, row.UnitCostRon, precision.RoundAmount(qtyBase * row.UnitCostRon, info),
            row.CostCenterId, row.ProjectId);
    }

    /// <summary>Linia manuală: UM-ul din setul articolului (53005), prețul și TVA-ul introduse (sau cota implicită a articolului), costul îl dă Stocurile la validare.</summary>
    public async Task<ReturnLineSave> ManualAsync(short lineNumber, int partnerId, string currency, decimal rate, SupplierReturnLineInput input, CancellationToken ct)
    {
        var data = await orders.LoadLineDataAsync(context.CompanyId, partnerId, [new OrderItemKey(input.ItemVariantId, input.UomId)], ct).ConfigureAwait(false);
        var item = data.Items.FirstOrDefault(i => i.ItemVariantId == input.ItemVariantId);
        if (item?.FactorToBase is not { } factor || factor <= 0m)
        {
            throw new ErpException(ErpErrorKind.Validation, "PURCH_UOM_NOT_IN_ITEM_SET", "O linie are o unitate de măsură care nu face parte din setul articolului.");
        }

        var vatRateId = input.VatRateId ?? item.VatRateId;
        var vatPercent = vatRateId == item.VatRateId ? item.VatPercent
            : data.VatPercents.TryGetValue(vatRateId, out var other) ? other
            : throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_REFERENCE", "Cota de TVA aleasă nu există.");
        var info = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        var price = input.UnitPrice ?? 0m;
        var net = precision.RoundAmount(input.Qty * price, info);
        var qtyBase = precision.RoundQuantity(input.Qty * factor, info);
        // Fiecare treaptă se verifică înaintea celei următoare: plafonul ține și înmulțirile următoare, și totalul, în tipul decimal și în coloane.
        if (!PreviewLimits.Fits(net) || !PreviewLimits.Fits(qtyBase))
        {
            throw ReturnErrors.TooLarge(lineNumber);
        }

        var netRon = currency == "RON" ? net : precision.RoundAmount(net * rate, info);
        if (!PreviewLimits.Fits(netRon))
        {
            throw ReturnErrors.TooLarge(lineNumber);
        }

        return new ReturnLineSave(lineNumber, input.ItemVariantId, item.UomId, factor, input.Qty, qtyBase, input.LotId, null,
            input.SerialId, null, null, null, price, 0m, vatRateId, net, netRon, precision.RoundAmount(netRon * vatPercent / 100m, info), null, null, null, null);
    }

    public Task<IReadOnlyList<ReturnReceiptLine>> ReceiptLinesAsync(IEnumerable<long> lineIds, CancellationToken ct) =>
        store.GetReceiptLinesAsync(context.CompanyId, [.. lineIds.Distinct()], ct);

    public static ReturnSave Totals(ReturnSave save) => save with
    {
        NetAmount = save.Lines.Sum(l => l.NetAmount), NetAmountRon = save.Lines.Sum(l => l.NetAmountRon), VatAmountRon = save.Lines.Sum(l => l.VatAmountRon),
        CostAmountRon = save.Lines.Sum(l => l.CostAmountRon ?? 0m),
    };

    /// <summary>Legăturile RETURN ale liniilor din NIR (una pe linie de retur, cantitatea de bază), în ciornă până la validare.</summary>
    public static IReadOnlyList<LinkRequest> Links(IReadOnlyList<ReturnLineSave> lines, IReadOnlyDictionary<int, long> lineIds, IReadOnlyDictionary<long, long> receiptOfLine) =>
        [.. lines.Where(l => l.SourceReceiptLineId is not null).Select(l => new LinkRequest(new SourceLineKey(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.GoodsReceipt,
            receiptOfLine[l.SourceReceiptLineId!.Value], l.SourceReceiptLineId.Value, PurchaseConsumptionGroups.Return), lineIds[l.LineNumber], l.QtyBase, null, null))];
}

internal sealed class GenerateSupplierReturnHandler(ISupplierReturnStore store, SupplierReturnBuilder builder, IDocumentLinkService links, IWarehouseLookup warehouses,
    ICurrentContext context, TimeProvider time, IAuditScope audit) : ICommandHandler<GenerateSupplierReturn, SupplierReturnSaved>
{
    public async Task<SupplierReturnSaved> Handle(GenerateSupplierReturn request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var rows = await builder.ReceiptLinesAsync(request.Picks.Select(p => p.SourceLineId!.Value), cancellationToken).ConfigureAwait(false);
        var picks = request.Picks.GroupBy(p => p.SourceLineId!.Value).Select(g => (LineId: g.Key, Qty: g.Sum(p => p.Qty ?? 0m))).ToList();
        if (picks.Any(p => rows.All(r => r.LineId != p.LineId)))
        {
            throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_REFERENCE", "O linie aleasă nu e a unui NIR validat și nestornat al firmei curente.");
        }

        var first = rows[0];
        if (rows.Any(r => r.PartnerId != first.PartnerId || r.WarehouseId != first.WarehouseId || r.CurrencyCode != first.CurrencyCode))
        {
            throw new ErpException(ErpErrorKind.Validation, PurchaseReceiptErrorCodes.ReceiptMixedSources,
                "Returul preia NIR-uri ale unui singur furnizor, din aceeași gestiune și în aceeași monedă.");
        }

        await ReceiptWarehouses.EnsureUsableAsync(warehouses, context, first.WarehouseId, cancellationToken).ConfigureAwait(false);
        var lines = new List<ReturnLineSave>();
        foreach (var (lineId, qty) in picks)
        {
            var qtyBase = qty;
            if (request.QtyInReceiptUom)
            {
                var lots = rows.Where(r => r.LineId == lineId).ToList();
                qtyBase = SupplierReturnBuilder.ToBase(lots[0], qty, lots.Sum(r => Math.Max(0m, r.TrackingQtyBase - r.ReturnedBase)));
            }

            foreach (var (row, part) in SupplierReturnBuilder.Allocate(rows, lineId, qtyBase))
            {
                lines.Add(await builder.FromReceiptAsync((short)(lines.Count + 1), row, part, cancellationToken).ConfigureAwait(false));
            }
        }

        var save = SupplierReturnBuilder.Totals(new ReturnSave(null, request.TransactionTypeId, first.PartnerId, first.DepotId, first.WarehouseId,
            request.ReturnDate ?? OrderDays.Today(time), first.CurrencyCode, first.ExchangeRate, request.ReasonId, request.Reason?.Trim(), request.ExpectCreditNote, null, null, null,
            request.Notes?.Trim(), 0m, 0m, 0m, 0m, lines, null));
        var written = await store.SaveAsync(companyId, save, context.UserId, cancellationToken).ConfigureAwait(false);
        var receiptOf = rows.GroupBy(r => r.LineId).ToDictionary(g => g.Key, g => g.First().ReceiptId);
        await links.ConsumeAsync(companyId, new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.SupplierReturn, written.Id), request.TransactionTypeId,
            SupplierReturnBuilder.Links(lines, written.LineIds, receiptOf), LinkState.Draft, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierReturn", written.Id, new { Generated = true, save.PartnerId, Lines = lines.Count, save.NetAmountRon });
        return new SupplierReturnSaved(written.Id, written.RowVersion);
    }
}

internal sealed class SaveSupplierReturnHandler(ISupplierReturnStore store, SupplierReturnBuilder builder, IDocumentLinkService links, ITransactionTypeService transactions,
    IWarehouseLookup warehouses, IExchangeRateProvider rates, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveSupplierReturn, SupplierReturnSaved>
{
    public async Task<SupplierReturnSaved> Handle(SaveSupplierReturn request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var existing = request.Id is { } id ? await store.GetAsync(companyId, id, cancellationToken).ConfigureAwait(false) ?? throw ReturnErrors.NotFound() : null;
        if (existing is not null)
        {
            await ReceiptWarehouses.EnsureUsableAsync(warehouses, context, existing.Header.WarehouseId, cancellationToken).ConfigureAwait(false);
        }

        await ReceiptWarehouses.EnsureUsableAsync(warehouses, context, request.WarehouseId, cancellationToken).ConfigureAwait(false);
        var transaction = existing is null
            ? await ManualTransactions.RequireAsync(transactions, companyId, request.TransactionTypeId, PurchaseDocumentTypes.SupplierReturn, cancellationToken).ConfigureAwait(false)
            : await transactions.GetAsync(existing.Header.TransactionTypeId, cancellationToken).ConfigureAwait(false);

        var manual = request.Lines.Where(l => l.SourceTrackingId is null).ToList();
        if (manual.Count > 0 && (!transaction.AllowManualLines || !context.HasPermission(PurchasingPermissions.ReturnManual)))
        {
            throw new ErpException(ErpErrorKind.Forbidden, "PURCH_RETURN_MANUAL_NOT_ALLOWED",
                "Liniile fără NIR cer o tranzacție de retur manual (RT-MAN) și dreptul Purch.Return.Manual.");
        }

        // Liniile din NIR își iau rândul de urmărire după Id: din ale returului existent sau din NIR-urile furnizorului.
        var trackingIds = request.Lines.Where(l => l.SourceTrackingId is not null).Select(l => l.SourceTrackingId!.Value).ToHashSet();
        var receiptLineIds = existing?.Lines.Where(l => l.SourceTrackingId is not null && trackingIds.Contains(l.SourceTrackingId.Value)).Select(l => l.SourceReceiptLineId!.Value)
            .ToList() ?? [];
        var rows = receiptLineIds.Count > 0 ? await builder.ReceiptLinesAsync(receiptLineIds, cancellationToken).ConfigureAwait(false) : [];
        if (trackingIds.Any(t => rows.All(r => r.TrackingId != t)))
        {
            throw ReturnErrors.TrackingMismatch("Un lot ales nu provine din NIR-urile returului; liniile noi din NIR se adaugă prin „Retur la furnizor” din NIR.");
        }

        var currency = (existing?.Header.CurrencyCode ?? request.CurrencyCode ?? "RON").ToUpperInvariant();
        var rate = existing?.Header.ExchangeRate
            ?? (currency == "RON" ? 1m : (await rates.GetRateAsync(currency, request.ReturnDate, cancellationToken).ConfigureAwait(false)).PerUnit);
        var lines = new List<ReturnLineSave>();
        foreach (var input in request.Lines)
        {
            var number = (short)(lines.Count + 1);
            if (input.SourceTrackingId is { } trackingId)
            {
                var row = rows.First(r => r.TrackingId == trackingId);
                // Cantitatea deja returnată din rând o include pe a acestei ciorne; se scade, ca rândul să poată fi păstrat sau mărit până la cât a intrat.
                var own = existing!.Lines.Where(l => l.SourceTrackingId == trackingId).Sum(l => l.QtyBase);
                var adjusted = row with { ReturnedBase = row.ReturnedBase - own };
                // Cantitatea neschimbată își păstrează baza; cea nouă e tot restul lotului sau conversia.
                var qtyBase = existing.Lines.FirstOrDefault(l => l.SourceTrackingId == trackingId && l.Qty == input.Qty)?.QtyBase
                    ?? SupplierReturnBuilder.ToBase(row, input.Qty, adjusted.TrackingQtyBase - adjusted.ReturnedBase);
                if (qtyBase > adjusted.TrackingQtyBase - adjusted.ReturnedBase)
                {
                    throw ReturnErrors.TrackingMismatch($"Linia {number}: cantitatea depășește ce a rămas nereturnat din lotul NIR-ului {row.ReceiptNumber}.");
                }

                lines.Add(await builder.FromReceiptAsync(number, adjusted, qtyBase, cancellationToken).ConfigureAwait(false));
            }
            else
            {
                lines.Add(await builder.ManualAsync(number, request.PartnerId, currency, rate, input, cancellationToken).ConfigureAwait(false));
            }
        }

        var partnerId = existing is not null && rows.Count > 0 ? existing.Header.PartnerId : request.PartnerId;
        var save = SupplierReturnBuilder.Totals(new ReturnSave(request.Id, transaction.Id, partnerId, existing?.Header.DepotId, request.WarehouseId, request.ReturnDate, currency,
            rate, request.ReasonId, request.Reason?.Trim(), request.ExpectCreditNote, request.TransportUit?.Trim(), request.VehicleNo?.Trim(), request.DriverName?.Trim(),
            request.Notes?.Trim(), 0m, 0m, 0m, 0m, lines, request.RowVersion));
        if (!PreviewLimits.Fits(save.NetAmount) || !PreviewLimits.Fits(save.NetAmountRon))
        {
            throw ReturnErrors.TotalTooLarge();
        }

        var written = await store.SaveAsync(companyId, save, context.UserId, cancellationToken).ConfigureAwait(false);

        var dest = new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.SupplierReturn, written.Id);
        var requests = SupplierReturnBuilder.Links(lines, written.LineIds, rows.GroupBy(r => r.LineId).ToDictionary(g => g.Key, g => g.First().ReceiptId));
        if (requests.Count > 0)
        {
            await links.ConsumeAsync(companyId, dest, transaction.Id, requests, LinkState.Draft, cancellationToken).ConfigureAwait(false);
        }
        else if (existing is not null)
        {
            await links.DeactivateAsync(dest, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Purch.SupplierReturn", written.Id, new { save.PartnerId, Lines = lines.Count, save.NetAmountRon, Manual = manual.Count });
        return new SupplierReturnSaved(written.Id, written.RowVersion);
    }
}

internal sealed class ValidateSupplierReturnHandler(ISupplierReturnStore store, IPurchaseDocumentLock documents, IDocumentLinkService links, IStockLedger ledger,
    INumberSeriesService numbers, IWarehouseLookup warehouses, IPeriodLock periods, Settings.IPurchaseSettingsStore settings, IOutbox outbox, IPrecisionService precision, ICurrentContext context, TimeProvider time,
    IAuditScope audit) : ICommandHandler<ValidateSupplierReturn, SupplierReturnValidated>
{
    private const string MovementType = "RETURN_TO_SUPPLIER";

    public async Task<SupplierReturnValidated> Handle(ValidateSupplierReturn request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        // Returul și NIR-urile lui, blocate înaintea citirii: cantitatea facturată a liniilor (TVA-ul nefacturat) nu se schimbă până la commit (R210, A5 4.11).
        await documents.LockAsync(companyId, PurchaseDocumentTypes.SupplierReturn, request.Id, cancellationToken).ConfigureAwait(false);
        var amounts = await precision.ResolveAsync(companyId, null, null, cancellationToken).ConfigureAwait(false);
        var detail = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ReturnErrors.NotFound();
        var h = detail.Header;
        await ReceiptWarehouses.EnsureUsableAsync(warehouses, context, h.WarehouseId, cancellationToken).ConfigureAwait(false);
        if (h.Status != SupplierReturnStatus.Draft)
        {
            throw new ErpException(ErpErrorKind.Conflict, "PURCH_INVALID_DATA", "Doar o ciornă de retur se poate valida.");
        }

        // Luna închisă se refuză aici, nu doar în Stocuri: fără Stocuri licențiate nu se scrie nicio mișcare (A4 4.12).
        await ReceiptPeriods.EnsureOpenAsync(periods, companyId, h.ReturnDate, cancellationToken).ConfigureAwait(false);

        // Cât din marfă e deja facturată și la ce valoare iese se calculează înainte de validare: după ea, returul de acum ar intra în „returnat validat”.
        var receiptRows = await store.GetReceiptLinesAsync(companyId, [.. detail.Lines
            .Where(l => l.SourceReceiptLineId is not null).Select(l => l.SourceReceiptLineId!.Value).Distinct()], cancellationToken).ConfigureAwait(false);
        var invoiced = SupplierReturnRules.InvoicedQuantities(detail.Lines, receiptRows);
        var costs = SupplierReturnRules.Costs(detail.Lines, receiptRows, amounts);
        // Seria RT implicita se creeaza daca lipseste (firmele activate inainte de retur sau cu serii definite manual), ca la activarea modulului.
        await settings.EnsureAsync(companyId, context.UserId, cancellationToken).ConfigureAwait(false);
        var number = (await numbers.NextAsync(companyId, PurchaseDocumentTypes.SupplierReturn, h.ReturnDate, cancellationToken).ConfigureAwait(false)).Formatted;
        await store.ValidateAsync(companyId, h.Id, number, OrderDays.Today(time), context.UserId, cancellationToken).ConfigureAwait(false);

        var movements = await PostStockAsync(detail, number, costs, cancellationToken).ConfigureAwait(false);
        await store.SetMovementsAsync(companyId, h.Id, [.. SupplierReturnRules.ByLine(movements)
            .Select(m => m with { InvoicedQtyBase = invoiced.TryGetValue(m.LineId, out var qty) ? qty : null })], cancellationToken).ConfigureAwait(false);
        await links.ActivateAsync(new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.SupplierReturn, h.Id), cancellationToken).ConfigureAwait(false);

        var validated = await store.GetAsync(companyId, h.Id, cancellationToken).ConfigureAwait(false) ?? throw ReturnErrors.NotFound();
        var accounting = SupplierReturnRules.Accounting(validated, number, ledger.IsEnabled, amounts);
        await outbox.EnqueueAsync(SupplierReturnRules.ToEvent(validated, number, accounting, companyId, context.CorrelationId), cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierReturn", h.Id, new { Number = number, validated.Header.NetAmountRon, validated.Header.CostAmountRon, Movements = movements.Count });
        return new SupplierReturnValidated(h.Id, number, validated.Header.NetAmountRon, validated.Header.CostAmountRon, [.. movements.Select(m => m.StockMovementId)],
            validated.Header.RowVersion);
    }

    /// <summary>
    /// Mișcările RETURN_TO_SUPPLIER, cu lotul și seria NIR-ului; liniile din NIR ies la valoarea cu care au intrat (<paramref name="costs"/>, cost impus). Linia manuală fără lot scris, la un articol
    /// urmărit pe loturi, iese din loturile alese de Stocuri (FEFO), deci poate avea mai multe mișcări. Fără Stocuri licențiate nu se scrie nimic, iar costul liniei rămâne cel
    /// din NIR (sau valoarea netă, la linia manuală).
    /// </summary>
    private async Task<IReadOnlyList<ReturnMovement>> PostStockAsync(SupplierReturnDetail detail, string number, IReadOnlyDictionary<long, decimal> costs, CancellationToken ct)
    {
        var h = detail.Header;
        if (!ledger.IsEnabled)
        {
            return [.. detail.Lines.Select(l => new ReturnMovement(l.Id, 0, costs.TryGetValue(l.Id, out var cost) ? cost : l.CostAmountRon ?? l.NetAmountRon))];
        }

        var requests = detail.Lines.Select(l => new StockMovementRequest(l.Id, 1, MovementType, h.DepotId, h.WarehouseId, l.ItemVariantId, -l.QtyBase,
            l.SourceTrackingId is null ? null : l.UnitCostRon, l.LotId, null, null, l.SerialId, l.CostCenterId, l.ProjectId, null)
            { InboundAmount = costs.TryGetValue(l.Id, out var cost) ? cost : null }).ToList();
        var posted = await ledger.PostAsync(new StockPostingRequest(context.CompanyId, PurchaseDocumentTypes.Module, PurchaseDocumentTypes.SupplierReturn, h.Id, number,
            h.ReturnDate, h.ReturnDate, h.PartnerId, false, requests), ct).ConfigureAwait(false);
        return [.. posted.Movements.Select(m => new ReturnMovement(m.SourceLineId, m.MovementId, Math.Abs(m.CostAmount)))];
    }
}

internal sealed class CancelSupplierReturnHandler(ISupplierReturnStore store, IDocumentLinkService links, ReceiptWarehouseAccess access, ICurrentContext context,
    IAuditScope audit) : ICommandHandler<CancelSupplierReturn, bool>
{
    public async Task<bool> Handle(CancelSupplierReturn request, CancellationToken cancellationToken)
    {
        var detail = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ReturnErrors.NotFound();
        await access.EnsureAsync(detail.Header.WarehouseId, ReturnErrors.NotFound, cancellationToken).ConfigureAwait(false);
        await store.CancelAsync(context.CompanyId, request.Id, context.UserId, cancellationToken).ConfigureAwait(false);
        await links.DeactivateAsync(new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.SupplierReturn, request.Id), cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierReturn", request.Id, new { Cancelled = true });
        return true;
    }
}

/// <summary>
/// Stornarea unui retur validat (A4 4.11; R216), într-o singură tranzacție: returul de stornare cu număr din seria RT, mișcările stornate la costul lor
/// (IStockLedger.ReverseAsync), legăturile RETURN dezactivate (marfa se poate returna din nou, iar NIR-ul nefacturat se poate storna) și ReturFurnizorStornat.
/// </summary>
internal sealed class ReverseSupplierReturnHandler(ISupplierReturnStore store, IPurchaseDocumentLock documents, IDocumentLinkService links, IStockLedger ledger,
    INumberSeriesService numbers, IWarehouseLookup warehouses, IPeriodLock periods, IOutbox outbox, ICurrentContext context, TimeProvider time, IAuditScope audit)
    : ICommandHandler<ReverseSupplierReturn, SupplierReturnReversed>
{
    public async Task<SupplierReturnReversed> Handle(ReverseSupplierReturn request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        // Returul și NIR-urile lui, blocate înaintea citirii, ca la validare: o notă de credit nouă din retur sau stornarea facturii așteaptă până la commit.
        await documents.LockAsync(companyId, PurchaseDocumentTypes.SupplierReturn, request.Id, cancellationToken).ConfigureAwait(false);
        var detail = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ReturnErrors.NotFound();
        var h = detail.Header;
        await ReceiptWarehouses.EnsureUsableAsync(warehouses, context, h.WarehouseId, cancellationToken).ConfigureAwait(false);
        if (h.Status != SupplierReturnStatus.Validated || h.ReversalOfId is not null)
        {
            throw new ErpException(ErpErrorKind.Conflict, "PURCH_INVALID_DATA", "Se stornează doar un retur validat, care nu e el însuși o stornare.");
        }

        var today = OrderDays.Today(time);
        var date = request.ReversalDate ?? today;
        await ReceiptPeriods.EnsureOpenAsync(periods, companyId, date, cancellationToken).ConfigureAwait(false);
        var number = (await numbers.NextAsync(companyId, PurchaseDocumentTypes.SupplierReturn, date, cancellationToken).ConfigureAwait(false)).Formatted;
        var written = await store.ReverseAsync(companyId, h.Id, number, date, today, request.Reason!.Trim(), context.UserId, cancellationToken).ConfigureAwait(false);

        IReadOnlyList<PostedMovementDto> movements = [];
        if (ledger.IsEnabled && detail.Lines.Any(l => l.StockMovementId is not null))
        {
            movements = (await ledger.ReverseAsync(new StockReversalRequest(companyId, PurchaseDocumentTypes.Module, h.Id, null, date, PurchaseDocumentTypes.SupplierReturn,
                written.Id, number) { SourceDocumentType = PurchaseDocumentTypes.SupplierReturn }, cancellationToken).ConfigureAwait(false)).Movements;
            await store.SetMovementsAsync(companyId, written.Id, SupplierReturnRules.ByLine(movements.Select(m => new ReturnMovement(written.LineMap[m.SourceLineId], m.MovementId,
                Math.Abs(m.CostAmount)))), cancellationToken).ConfigureAwait(false);
        }

        await links.DeactivateAsync(new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.SupplierReturn, h.Id), cancellationToken).ConfigureAwait(false);
        var reversal = await store.GetAsync(companyId, written.Id, cancellationToken).ConfigureAwait(false) ?? throw ReturnErrors.NotFound();
        await outbox.EnqueueAsync(SupplierReturnRules.ToReversalEvent(reversal, h.Id, number, companyId, context.CorrelationId), cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierReturn", h.Id, new { Reversal = number, ReversalId = written.Id, Movements = movements.Count, request.Reason });
        return new SupplierReturnReversed(written.Id, number, [.. movements.Select(m => m.MovementId)], reversal.Header.RowVersion);
    }
}

/// <summary>Blocul contabil și evenimentele returului (A4 4.7, 5.1).</summary>
public static class SupplierReturnRules
{
    /// <summary>Un singur rând pe linie, cu costul adunat și cu prima ei mișcare: linia manuală fără lot scris poate ieși din mai multe loturi.</summary>
    public static IReadOnlyList<ReturnMovement> ByLine(IEnumerable<ReturnMovement> movements) =>
        [.. movements.GroupBy(m => m.LineId).Select(g => g.First() with { CostAmountRon = g.Sum(m => m.CostAmountRon) })];

    /// <summary>
    /// Cât din fiecare linie venită din NIR se contează ca marfă deja facturată (R216): se returnează întâi ce nu era facturat din linia de NIR (recepționat − facturat −
    /// returnat ca nefacturat), în ordinea liniilor. Marfa returnată ca facturată nu se scade: e acoperită de facturi, deci e deja în „facturat”.
    /// </summary>
    public static IReadOnlyDictionary<long, decimal> InvoicedQuantities(IReadOnlyList<SupplierReturnLineDto> lines, IReadOnlyList<ReturnReceiptLine> receiptRows)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var uninvoiced = receiptRows.GroupBy(r => r.LineId)
            .ToDictionary(g => g.Key, g => Math.Max(0m, g.First().AcceptedQtyBase - g.First().InvoicedBase - g.First().LineReturnedUninvoicedBase));
        var invoiced = new Dictionary<long, decimal>();
        foreach (var line in lines.Where(l => l.SourceReceiptLineId is not null))
        {
            var receiptLine = line.SourceReceiptLineId!.Value;
            var share = Math.Min(line.QtyBase, uninvoiced.GetValueOrDefault(receiptLine));
            uninvoiced[receiptLine] = uninvoiced.GetValueOrDefault(receiptLine) - share;
            invoiced[line.Id] = line.QtyBase - share;
        }

        return invoiced;
    }

    /// <summary>
    /// Valoarea la care iese marfa fiecărei linii din NIR (R313): partea ei din valoarea cu care a intrat rândul de urmărire, rotunjită pe cumulat cu retururile validate. Rândul
    /// returnat tot, dintr-o dată sau pe rând, scoate exact cât a intrat, deci pe 408 nu rămâne rest. NIR-ul dinainte de R313 nu are valoarea rândului: lipsește din rezultat,
    /// iar marfa lui iese la cantitatea × costul unitar, cum a intrat.
    /// </summary>
    public static IReadOnlyDictionary<long, decimal> Costs(IReadOnlyList<SupplierReturnLineDto> lines, IReadOnlyList<ReturnReceiptLine> receiptRows, PrecisionInfo amounts)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var rows = receiptRows.Where(r => r.EntryCostRon is not null).ToDictionary(r => r.TrackingId);
        var taken = new Dictionary<long, (decimal Qty, decimal Cost)>();
        var costs = new Dictionary<long, decimal>();
        foreach (var line in lines)
        {
            if (line.SourceTrackingId is not { } tracking || !rows.TryGetValue(tracking, out var row))
            {
                continue;
            }

            var before = taken.GetValueOrDefault(tracking, (Qty: row.EntryReturnedBase, Cost: row.EntryReturnedCostRon));
            var (qty, entry) = (before.Qty + line.QtyBase, row.EntryCostRon!.Value);
            var covered = qty >= row.TrackingQtyBase ? entry : PrecisionRounding.Amount(entry * qty / row.TrackingQtyBase, amounts);
            // Un retur stornat între timp poate lăsa pe celelalte cu un ban în plus față de partea lor.
            var cost = Math.Max(0m, covered - before.Cost);
            costs[line.Id] = cost;
            taken[tracking] = (qty, before.Cost + cost);
        }

        return costs;
    }

    /// <summary>
    /// Componentele returului (modelul ReturFurnizorValidat din C2): „Vat” = TVA-ul liniilor NIR încă nefacturate (408 = 4428), în proporția cantității returnate care nu
    /// fusese facturată; „StockDirect” = valoarea mărfii la cost, doar fără Stocuri licențiate (408 = 371). Ieșirea din stoc o contează mișcarea RETURN_TO_SUPPLIER.
    /// </summary>
    public static AccountingPayload? Accounting(SupplierReturnDetail ret, string number, bool stockEnabled, PrecisionInfo amounts)
    {
        var h = ret.Header;
        var components = new List<AccountingComponent>();
        foreach (var line in ret.Lines)
        {
            AccountingComponent Component(string name, decimal amountRon) => new(name, amountRon, amountRon)
            {
                PartnerId = h.PartnerId, WarehouseId = h.WarehouseId, CostCenterId = line.CostCenterId, ProjectId = line.ProjectId,
                SourceLineRef = line.Id.ToString(CultureInfo.InvariantCulture),
            };

            if (line.InvoicedQtyBase is { } invoiced && invoiced < line.QtyBase && line.VatAmountRon != 0m)
            {
                var share = line.QtyBase - invoiced;
                var vat = share == line.QtyBase ? line.VatAmountRon : PrecisionRounding.Amount(line.VatAmountRon * share / line.QtyBase, amounts);
                if (vat != 0m)
                {
                    components.Add(Component("Vat", vat));
                }
            }

            if (!stockEnabled && (line.CostAmountRon ?? line.NetAmountRon) is var cost and not 0m)
            {
                components.Add(Component("StockDirect", cost));
            }
        }

        return components.Count == 0
            ? null
            : new AccountingPayload(PurchaseDocumentTypes.SupplierReturn, number, h.ReturnDate, h.ReturnDate, "RON", 1m, [], components)
            {
                SourceModule = "Purchasing", DocumentId = h.Id, PartnerId = h.PartnerId,
            };
    }

    public static ReturFurnizorValidat ToEvent(SupplierReturnDetail ret, string number, AccountingPayload? accounting, int companyId, Guid correlationId)
    {
        var h = ret.Header;
        return new ReturFurnizorValidat(h.Id, number, h.PartnerId, h.WarehouseId, h.ReturnDate, h.ExpectCreditNote,
            EventLines(ret))
        {
            Accounting = accounting, CompanyId = companyId, CorrelationId = correlationId,
        };
    }

    /// <summary>
    /// ReturFurnizorStornat: blocul contabil nu are sume, fiindcă nota returului se inversează cu sumele ei (C2 4.2, ReversedDocumentId); la returul fără notă (marfă
    /// facturată toată, cu Stocuri) nu e nimic de inversat.
    /// </summary>
    public static ReturFurnizorStornat ToReversalEvent(SupplierReturnDetail reversal, long returnId, string number, int companyId, Guid correlationId)
    {
        ArgumentNullException.ThrowIfNull(reversal);
        var h = reversal.Header;
        return new ReturFurnizorStornat(returnId, h.Id, number, h.PartnerId, h.WarehouseId, h.ReturnDate, EventLines(reversal))
        {
            Accounting = new AccountingPayload(PurchaseDocumentTypes.SupplierReturn, number, h.ReturnDate, h.ReturnDate, "RON", 1m, [], [])
            {
                SourceModule = "Purchasing", DocumentId = h.Id, PartnerId = h.PartnerId, IsReversal = true, ReversedDocumentId = returnId,
            },
            CompanyId = companyId, CorrelationId = correlationId,
        };
    }

    private static IReadOnlyList<ReturnEventLine> EventLines(SupplierReturnDetail ret) => [.. ret.Lines.Select(l => new ReturnEventLine(l.Id, l.ItemVariantId, l.LotCode,
        l.QtyBase, l.UnitPrice, l.UnitCostRon ?? 0m, l.NetAmountRon, l.VatAmountRon, l.SourceReceiptLineId))];
}
