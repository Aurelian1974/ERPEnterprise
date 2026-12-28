using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Inventory.Contracts;
using Erp.Sales.Application.Orders;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.DeliveryNotes;

/// <summary>
/// Liniile si antetul avizului (V4 3.2): din comanda, pretul, discountul si TVA-ul copiate proportional cu cantitatea de baza (V2 regula 8), clientul, punctul
/// de livrare, gestiunea si moneda ale comenzii (52354); fara comanda (AV-MAN), pretul din motorul de pret (suprascris doar cu Sales.Price.Override), UM-ul
/// din setul articolului. Valorile in lei la cursul BNR al datei avizului.
/// </summary>
public sealed class DeliveryNoteBuilder(IDeliveryNoteStore store, IQuoteStore quotes, ICustomerTermsProvider terms, IPriceEngine prices,
    IPrecisionService precision, IExchangeRateProvider rates, IWarehouseLookup warehouses, ICurrentContext context)
{
    public const string ManualBehavior = "SalesDeliveryNote.Manual";
    public const string FromOrderBehavior = "SalesDeliveryNote.FromOrder";
    public const string FromDeliveryOrderBehavior = "DeliveryNote.FromDeliveryOrder";
    public const string ConsignmentBehavior = "DeliveryNote.Consignment";
    public const string ReversalBehavior = "DeliveryNote.Reversal";

    public async Task<IReadOnlyList<DeliverySourceLine>> OrderLinesAsync(IEnumerable<long> lineIds, CancellationToken ct)
    {
        var ids = lineIds.Distinct().ToList();
        return ids.Count == 0 ? [] : await store.GetOrderLinesAsync(context.CompanyId, ids, ct).ConfigureAwait(false);
    }

    /// <summary>Comanda poate fi livrata: confirmata, fara oprire de credit (52005) si fara avans asteptat (52222).</summary>
    public static void EnsureDeliverable(DeliverySourceLine row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.OrderStatus != SalesOrderStatus.Confirmed)
        {
            throw OrderErrors.Locked($"Comanda {row.SalesOrderNumber} nu este confirmată sau nu mai are rest de livrat.");
        }

        if (row.CreditHold)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_CREDIT_LIMIT_EXCEEDED",
                $"Comanda {row.SalesOrderNumber} este oprită pentru credit; nu se livrează până la deblocare.");
        }

        if (row.AdvanceHold)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_ORDER_ADVANCE_HOLD", $"Comanda {row.SalesOrderNumber} așteaptă avansul; nu se livrează încă.");
        }
    }

    /// <summary>Un client, un punct de livrare (52354), o gestiune si o moneda pe aviz; fiecare comanda livrabila.</summary>
    public static DeliverySourceLine EnsureSameDelivery(IReadOnlyList<DeliverySourceLine> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var first = rows[0];
        if (rows.Any(r => r.PartnerId != first.PartnerId || r.DeliveryPointId != first.DeliveryPointId))
        {
            throw DeliveryNoteErrors.Mixed("Avizul cuprinde comenzi ale unui singur client și ale unui singur punct de livrare.");
        }

        if (rows.Any(r => r.WarehouseId != first.WarehouseId || r.CurrencyCode != first.CurrencyCode))
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_WAREHOUSE_INVALID", "Avizul ia linii dintr-o singură gestiune și în aceeași monedă.");
        }

        foreach (var row in rows)
        {
            EnsureDeliverable(row);
        }

        return first;
    }

    public async Task<(DeliveryNoteSave Save, IReadOnlyList<DeliverySourceLine> Rows)> BuildAsync(SaveDeliveryNote request, TransactionTypeDto transaction,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(transaction);
        var companyId = context.CompanyId;
        var consignment = transaction.Behavior == ConsignmentBehavior;
        var manual = request.Lines.Where(l => l.SalesOrderLineId is null).ToList();
        var fromOrder = request.Lines.Where(l => l.SalesOrderLineId is not null).ToList();
        if (transaction.Behavior == ManualBehavior && fromOrder.Count > 0)
        {
            throw SalesErrors.InvalidReference("Avizul fără comandă nu preia linii de comandă; folosiți avizul din comandă.");
        }

        if (manual.Count > 0 && transaction.Behavior != ManualBehavior && !transaction.AllowManualLines)
        {
            throw new ErpException(ErpErrorKind.Forbidden, "SALES_MANUAL_LINES_NOT_ALLOWED", "Tranzacția avizului din comandă nu permite linii fără comandă.");
        }

        var rows = await OrderLinesAsync(fromOrder.Select(l => l.SalesOrderLineId!.Value), ct).ConfigureAwait(false);
        if (fromOrder.Any(l => rows.All(r => r.LineId != l.SalesOrderLineId)))
        {
            throw SalesErrors.InvalidReference("O linie aleasă nu este o linie de articol a unei comenzi a firmei.");
        }

        // Avizul direct din comanda nu ia cantitatea aflata in pregatire pe o dispozitie (V4 3.1): aceea pleaca doar cu avizul AV-DL al dispozitiei.
        if (transaction.Behavior != FromDeliveryOrderBehavior)
        {
            foreach (var group in fromOrder.GroupBy(l => l.SalesOrderLineId!.Value))
            {
                var row = rows.First(r => r.LineId == group.Key);
                if (row.PreparingQtyBase > 0m && group.Sum(l => l.Qty) > row.OpenQtyBase - row.PreparingQtyBase)
                {
                    throw new ErpException(ErpErrorKind.Conflict, "SALES_DELIVERY_OVER_OPEN",
                        $"Comanda {row.SalesOrderNumber}: {row.PreparingQtyBase:0.###} sunt în pregătire pe o dispoziție de livrare; avizul direct poate lua cel mult {Math.Max(0m, row.OpenQtyBase - row.PreparingQtyBase):0.###}.");
                }
            }
        }

        var effective = await terms.GetEffectiveAsync(companyId, request.PartnerId, ct).ConfigureAwait(false);
        int warehouseId;
        string currency;
        var deliveryPointId = request.DeliveryPointId;
        var payerId = effective.PayerPartnerId;
        var customerRef = request.CustomerOrderRef;
        var shipping = request.ShippingMethodId;
        if (rows.Count > 0)
        {
            var first = EnsureSameDelivery(rows);
            if (first.PartnerId != request.PartnerId)
            {
                throw DeliveryNoteErrors.Mixed("Liniile din comandă sunt ale altui client decât al avizului.");
            }

            if (request.WarehouseId is { } chosen && chosen != first.WarehouseId)
            {
                throw new ErpException(ErpErrorKind.Validation, "SALES_WAREHOUSE_INVALID", "Avizul din comandă ia gestiunea liniilor comenzii.");
            }

            (warehouseId, currency, deliveryPointId, payerId) = (first.WarehouseId, first.CurrencyCode.Trim(), first.DeliveryPointId, first.PayerPartnerId);
            customerRef ??= first.CustomerOrderRef;
            shipping ??= first.ShippingMethodId;
        }
        else
        {
            warehouseId = request.WarehouseId ?? effective.DefaultWarehouseId
                ?? throw new ErpException(ErpErrorKind.Validation, "SALES_WAREHOUSE_INVALID", "Alegeți gestiunea din care pleacă marfa.");
            currency = (request.CurrencyCode ?? effective.CurrencyCode).ToUpperInvariant();
            shipping ??= effective.ShippingMethodId;
        }

        await SalesWarehouses.EnsureAsync(warehouses, warehouseId, companyId, "Gestiunea avizului", ct).ConfigureAwait(false);
        if (consignment)
        {
            await EnsureConsignmentWarehouseAsync(request.ConsignmentWarehouseId, request.PartnerId, warehouseId, ct).ConfigureAwait(false);
        }

        var rate = currency == "RON" ? 1m : (await rates.GetRateAsync(currency, request.DocDate, ct).ConfigureAwait(false)).PerUnit;
        var info = await precision.ResolveAsync(companyId, null, null, ct).ConfigureAwait(false);
        decimal R(decimal v) => PrecisionRounding.Amount(v, info);
        decimal Ron(decimal v) => currency == "RON" ? v : R(v * rate);

        var numbered = request.Lines.Select((l, i) => (LineNo: (short)(i + 1), Input: l)).ToList();
        var manualLines = numbered.Where(n => n.Input.SalesOrderLineId is null).ToList();
        var priced = manualLines.Count > 0
            ? await ManualAsync(request, transaction.Id, warehouseId, deliveryPointId, currency, effective, manualLines, consignment, ct).ConfigureAwait(false)
            : [];
        var lines = new List<DeliveryLineSave>();
        foreach (var (lineNo, input) in numbered)
        {
            var lots = (input.Lots ?? []).Select(t => new DeliveryLotSave(t.LotId, t.SerialId, t.LotCode, t.ExpiryDate, t.QtyBase)).ToList();
            if (input.SalesOrderLineId is { } orderLineId)
            {
                var row = rows.First(r => r.LineId == orderLineId);
                if (row.UnitPrice is not { } unit || row.VatRateId is not { } vatRateId)
                {
                    throw new ErpException(ErpErrorKind.Conflict, "SALES_LINE_PRICE_MISSING", $"Linia comenzii {row.SalesOrderNumber} nu are preț sau cotă de TVA.");
                }

                // Cantitatea liniei din comanda este in UM de baza (ca restul DELIVER); cantitatea in UM-ul comenzii si valorile se iau proportional.
                // Consignatia muta marfa la cost, fara valori de vanzare (V4 3.10): pretul si valorile raman zero, venitul vine din FV-CSG.
                var qtyBase = input.Qty;
                var share = qtyBase / row.QtyBase;
                var net = consignment ? 0m : R(row.NetAmount * share);
                var vat = consignment ? 0m : R(row.VatAmount * share);
                lines.Add(new DeliveryLineSave(lineNo, orderLineId, row.ItemVariantId, row.UomId, PrecisionRounding.Stored(row.Qty * share), qtyBase, row.ListPrice,
                    consignment ? 0m : unit, consignment ? 0m : row.ManualDiscountPct, vatRateId, row.VatPercent, net, vat, Ron(net), Ron(vat), Trim(input.CustomerItemCode) ?? row.CustomerItemCode,
                    row.MinShelfLifeDays, lots));
            }
            else
            {
                var p = priced[lineNo];
                lines.Add(p with { NetAmountRon = Ron(p.NetAmount), VatAmountRon = Ron(p.VatAmount), Lots = lots });
            }
        }

        var netTotal = lines.Sum(l => l.NetAmount);
        var vatTotal = lines.Sum(l => l.VatAmount);
        var netRon = lines.Sum(l => l.NetAmountRon);
        var vatRon = lines.Sum(l => l.VatAmountRon);
        var save = new DeliveryNoteSave(request.Id, transaction.Id, request.DocDate, request.PartnerId, deliveryPointId, payerId, warehouseId, null,
            Trim(customerRef), currency, rate, shipping, request.CarrierPartnerId, Trim(request.VehicleNo)?.ToUpperInvariant(),
            Trim(request.TrailerNo)?.ToUpperInvariant(), Trim(request.DriverName), Trim(request.DelegateName), Trim(request.DelegateIdDocument),
            request.PackagesCount, request.NetWeightKg ?? 0m, request.GrossWeightKg ?? 0m, netTotal, vatTotal, netTotal + vatTotal, netRon, vatRon,
            netRon + vatRon, !consignment && request.PrintValues, Trim(request.NoteToCustomer), lines, request.RowVersion,
            ConsignmentWarehouseId: consignment ? request.ConsignmentWarehouseId : null);
        return (save, rows);
    }

    /// <summary>Gestiunea de consignatie: de tipul „La terti” (S1), a acestui client, activa, alta decat gestiunea de plecare (52361).</summary>
    public async Task EnsureConsignmentWarehouseAsync(int? consignmentWarehouseId, int partnerId, int fromWarehouseId, CancellationToken ct)
    {
        var target = consignmentWarehouseId is { } id ? await warehouses.GetAsync(id, ct).ConfigureAwait(false) : null;
        if (target is null || target.CompanyId != context.CompanyId || !target.IsActive || target.Kind != WarehouseKind.AtThirdParty
            || target.ThirdPartyId != partnerId || target.Id == fromWarehouseId)
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_CONSIGNMENT_WAREHOUSE_INVALID",
                "Alegeți gestiunea de consignație a clientului (de tipul „La terți”, cu clientul ca terț).");
        }
    }

    /// <summary>Legaturile DELIVER ale liniilor din comanda (cantitatea de baza), in ciorna pana la validare.</summary>
    public static IReadOnlyList<LinkRequest> Links(IReadOnlyList<DeliveryLineSave> lines, IReadOnlyDictionary<short, long> lineIds,
        IReadOnlyList<DeliverySourceLine> rows) =>
        [.. lines.Where(l => l.SalesOrderLineId is not null).Select(l => new LinkRequest(new SourceLineKey(SalesDocumentTypes.Module, SalesDocumentTypes.Order,
            rows.First(r => r.LineId == l.SalesOrderLineId).SalesOrderId, l.SalesOrderLineId, SalesConsumptionGroups.Deliver), lineIds[l.LineNo], l.QtyBase,
            null, null))];

    /// <summary>
    /// Liniile fara comanda pretuite ca pe aviz (motorul de pret V2, suprascrierea doar cu Sales.Price.Override, UM-ul din setul articolului), pentru factura
    /// fara sursa (V5 3.1): fara gestiune, cu tipul de document dat motorului de pret. Intoarce liniile in ordinea cererii (LineNo de la 1), cu valorile in
    /// moneda documentului.
    /// </summary>
    public async Task<IReadOnlyList<DeliveryLineSave>> PriceManualAsync(SaveDeliveryNote request, int transactionTypeId, SalesDocumentType documentType,
        string currency, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var effective = await terms.GetEffectiveAsync(context.CompanyId, request.PartnerId, ct).ConfigureAwait(false);
        var numbered = request.Lines.Select((l, i) => (LineNo: (short)(i + 1), Input: l)).ToList();
        var priced = await ManualAsync(request, transactionTypeId, request.WarehouseId, request.DeliveryPointId, currency, effective, numbered, false, ct,
            documentType).ConfigureAwait(false);
        return [.. numbered.Select(n => priced[n.LineNo])];
    }

    private async Task<Dictionary<short, DeliveryLineSave>> ManualAsync(SaveDeliveryNote request, int transactionTypeId, int? warehouseId, int? deliveryPointId,
        string currency, EffectiveCustomerTerms effective, IReadOnlyList<(short LineNo, SalesDeliveryNoteLineInput Input)> inputs, bool unpriced, CancellationToken ct,
        SalesDocumentType documentType = SalesDocumentType.SalesDeliveryNote)
    {
        var companyId = context.CompanyId;
        var data = await quotes.LoadLineDataAsync(companyId, request.PartnerId, request.DocDate,
            [.. inputs.Select(i => (i.Input.ItemVariantId, i.Input.UomId)).Distinct()], ct).ConfigureAwait(false);
        if (data.Partner is not { IsCustomer: true, IsActive: true })
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_PARTNER_NOT_CUSTOMER", "Partenerul nu este un client activ.");
        }

        var items = data.Items.ToDictionary(i => (i.ItemVariantId, i.RequestedUomId));
        foreach (var (_, input) in inputs)
        {
            if (!items.TryGetValue((input.ItemVariantId, input.UomId), out var item) || !item.IsActive)
            {
                throw new ErpException(ErpErrorKind.Validation, "SALES_VARIANT_NOT_SELLABLE", "O linie are o variantă inexistentă sau inactivă.");
            }

            if (item.FactorToBase is not > 0m)
            {
                throw new ErpException(ErpErrorKind.Validation, "SALES_LINE_QTY_INVALID", $"Unitatea de măsură a liniei {item.VariantCode} nu e în setul articolului.");
            }
        }

        var priced = new Dictionary<int, PricedLineDto>();
        if (!unpriced && await prices.ResolvePriceListAsync(companyId, request.PartnerId, currency, ct).ConfigureAwait(false) is { } listId)
        {
            var result = await prices.PriceAsync(new PriceRequest(companyId, request.PartnerId, deliveryPointId, documentType,
                transactionTypeId, listId, request.DocDate, currency, effective.PaymentMethodId, effective.SalesAgentId, context.UserId, null, [],
                [.. inputs.Select(i => new PriceRequestLine(i.LineNo, i.Input.ItemVariantId, items[(i.Input.ItemVariantId, i.Input.UomId)].UomId, i.Input.Qty,
                    warehouseId, request.DocDate, null, null, []))]), ct).ConfigureAwait(false);
            priced = result.Lines.ToDictionary(l => l.LineKey);
        }

        var lines = new Dictionary<short, DeliveryLineSave>();
        foreach (var (lineNo, input) in inputs)
        {
            var item = items[(input.ItemVariantId, input.UomId)];
            var p = priced.GetValueOrDefault(lineNo);
            var unit = unpriced ? 0m : input.UnitPrice ?? p?.UnitPrice
                ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_LINE_PRICE_MISSING", $"Articolul {item.VariantCode} nu are preț în lista clientului.");
            if (!unpriced && input.UnitPrice is { } typed && typed != p?.UnitPrice && !context.HasPermission(SalesPermissions.PriceOverride))
            {
                throw new ErpException(ErpErrorKind.Forbidden, "SALES_PRICE_OVERRIDE_NOT_ALLOWED", "Schimbarea prețului cere dreptul Sales.Price.Override.");
            }

            var itemInfo = await precision.ResolveAsync(companyId, item.ItemId, null, ct).ConfigureAwait(false);
            var discount = unpriced ? 0m : input.DiscountPct ?? 0m;
            var net = PrecisionRounding.Amount(input.Qty * unit * (1m - (discount / 100m)), itemInfo);
            var vat = PrecisionRounding.Amount(net * item.VatPercent / 100m, itemInfo);
            var qtyBase = PrecisionRounding.Quantity(input.Qty * item.FactorToBase!.Value, itemInfo);
            lines[lineNo] = new DeliveryLineSave(lineNo, null, item.ItemVariantId, item.UomId, input.Qty, qtyBase, p?.ListPrice, unit, discount, item.VatRateId,
                item.VatPercent, net, vat, net, vat, Trim(input.CustomerItemCode) ?? item.CustomerItemCode, null, []);
        }

        return lines;
    }

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// Comenzile atinse de un aviz validat sau stornat (V4 3.3, 3.8; V3 4.8): starea (Inchisa fara rest, Confirmata cu rest primit inapoi) si rezervarea refacuta
/// pe restul ramas (S5). Comanda se citeste fara filtrul de portofoliu: depozitul livreaza si comenzile altor agenti.
/// </summary>
public sealed class DeliveryOrderSync(IDeliveryNoteStore store, ISalesOrderStore orders, OrderReservations reservations, ICurrentContext context)
{
    public async Task SyncAsync(IEnumerable<long> orderIds, DateOnly today, CancellationToken ct)
    {
        var ids = orderIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return;
        }

        await store.SyncOrdersAsync(context.CompanyId, ids, context.UserId, ct).ConfigureAwait(false);
        foreach (var id in ids)
        {
            var order = await orders.GetAsync(context.CompanyId, id, 0, today, ct).ConfigureAwait(false);
            if (order is null)
            {
                continue;
            }

            var settings = await orders.LoadSettingsAsync(context.CompanyId, order.Header.PartnerId, ct, id).ConfigureAwait(false);
            await reservations.SyncAsync(order, settings, today, [], ct).ConfigureAwait(false);
        }
    }
}

/// <summary>
/// Evenimentele avizului cu blocul de contare (V4 5.1; modelele LivrareEfectuata si AvizStornat din C2): pe fiecare linie „Net” (418 = 707) si „Vat”
/// (418 = 4428), in lei, cu clientul si gestiunea. Descarcarea de gestiune (607 = 371) o conteaza miscarea de stoc (MiscareStocValidata).
/// </summary>
public static class DeliveryNoteEvents
{
    public static AccountingPayload? Accounting(SalesDeliveryNoteDetail note)
    {
        ArgumentNullException.ThrowIfNull(note);
        var h = note.Header;
        var components = new List<AccountingComponent>();
        foreach (var line in note.Lines)
        {
            AccountingComponent Component(string name, decimal amountRon) => new(name, amountRon, amountRon)
            {
                PartnerId = h.PartnerId, WarehouseId = h.WarehouseId, SourceLineRef = line.Id.ToString(CultureInfo.InvariantCulture),
            };

            if (line.NetAmountRon != 0m)
            {
                components.Add(Component("Net", line.NetAmountRon));
            }

            if (line.VatAmountRon != 0m)
            {
                components.Add(Component("Vat", line.VatAmountRon));
            }
        }

        return components.Count == 0
            ? null
            : new AccountingPayload(SalesDocumentTypes.DeliveryNote, h.Number, h.DocDate, h.DocDate, "RON", 1m, [], components)
            {
                SourceModule = "Sales", DocumentId = h.Id, PartnerId = h.PartnerId, IsReversal = h.IsReversal, ReversedDocumentId = h.ReversalOfId,
            };
    }

    public static LivrareEfectuata Delivered(SalesDeliveryNoteDetail note, int companyId, Guid correlationId)
    {
        ArgumentNullException.ThrowIfNull(note);
        var h = note.Header;
        // Consignatia nu e vanzare: fara contare de venit (V4 3.10; transferul 371 -> 357 il conteaza miscarea de stoc). Avizul intern al facturii cu
        // livrare nu trece prin 418 (V4 3.6): venitul il conteaza factura.
        return new LivrareEfectuata(h.Id, h.Number!, h.PartnerId, h.WarehouseId, h.DocDate, h.IsInvoiceDelivery, h.IsConsignment, Lines(note))
        {
            Accounting = h.IsConsignment || h.IsInvoiceDelivery ? null : Accounting(note), CompanyId = companyId, CorrelationId = correlationId,
        };
    }

    /// <summary>
    /// Stornarea care acopera singura tot avizul inverseaza nota lui, cu conturile ei. Stornarea unei parti (refuzul, V4 3.8), cea de dupa un retur, o factura
    /// sau alta stornare scad din 418 numai valoarea ei (modelul AvizStornat): nota avizului ramane, altfel partea cealalta s-ar scadea de doua ori.
    /// </summary>
    public static AvizStornat Reversed(SalesDeliveryNoteDetail original, SalesDeliveryNoteDetail reversal, bool fully, int companyId, Guid correlationId)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(reversal);
        var h = reversal.Header;
        var whole = original.Lines.All(l => reversal.Lines.Where(r => r.ReversalOfLineId == l.Id).Sum(r => r.QtyBase) == l.QtyBase);
        var accounting = Accounting(reversal);
        return new AvizStornat(h.ReversalOfId!.Value, h.Id, h.Number!, h.PartnerId, h.DocDate, h.ReasonId, fully, Lines(reversal))
        {
            Accounting = whole || accounting is null ? accounting : accounting with { ReversedDocumentId = null },
            CompanyId = companyId, CorrelationId = correlationId,
        };
    }

    private static List<DeliveryEventLine> Lines(SalesDeliveryNoteDetail note) =>
        [.. note.Lines.Select(l => new DeliveryEventLine(l.Id, l.SalesOrderLineId, l.ItemVariantId, l.QtyBase, l.NetAmountRon, l.VatAmountRon,
            l.CostAmountRon ?? 0m))];
}
