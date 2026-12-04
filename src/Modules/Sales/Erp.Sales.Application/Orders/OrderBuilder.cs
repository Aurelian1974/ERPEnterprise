using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Sales.Application.Agents;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.Orders;

/// <summary>
/// Data promisa (V3 3.9, regula 7): pentru fiecare livrare, in ordinea datelor, prima zi z de la data ceruta − PickLeadDays (dar nu inainte de azi) in care
/// disponibilul proiectat (plus partea proprie a liniei, ca linia sa nu se concureze singura) acopera cantitatea cumulata a livrarilor pana la ea; data
/// promisa = z + PickLeadDays, nu mai devreme de data ceruta. Fara acoperire in orizont: fara data (null).
/// </summary>
public static class PromiseCalculator
{
    /// <summary>
    /// Ce acopera disponibilul la data ceruta a fiecarei livrari (macheta v3-06), in UM de baza: proiectatul din ziua de pregatire (data ceruta − PickLeadDays,
    /// nu inainte de azi), plus partea proprie a liniei, minus livrarile anterioare ale liniei; intre 0 si cantitatea livrarii.
    /// </summary>
    public static IReadOnlyList<decimal> AvailableAtRequested(IReadOnlyList<ProjectedAvailabilityDto> projected, decimal ownQty,
        IReadOnlyList<(DateOnly RequestedDate, decimal QtyBase)> schedules, short pickLeadDays, DateOnly today)
    {
        var days = projected.OrderBy(d => d.Day).ToList();
        var result = new decimal[schedules.Count];
        var before = 0m;
        foreach (var (s, i) in schedules.Select((s, i) => (s, i)).OrderBy(x => x.s.RequestedDate).ThenBy(x => x.i))
        {
            var start = s.RequestedDate.AddDays(-pickLeadDays);
            if (start < today)
            {
                start = today;
            }

            var day = days.FirstOrDefault(d => d.Day >= start) ?? days.LastOrDefault();
            var free = (day?.Projected ?? 0m) + ownQty - before;
            result[i] = Math.Clamp(free, 0m, s.QtyBase);
            before += s.QtyBase;
        }

        return result;
    }

    /// <summary>
    /// Propunerea de impartire a unei livrari (macheta v3-06): cat e disponibil la data ceruta pleaca atunci, restul la data la care se acopera totul.
    /// Cantitatile sunt in UM liniei (factor = Qty / QtyBase), partea de la data ceruta rotunjita in jos (la intreg cand cantitatea livrarii e intreaga).
    /// Fara propunere cand totul e disponibil, cand nimic nu e disponibil sau cand data acoperirii nu e dupa data ceruta.
    /// </summary>
    public static IReadOnlyList<(DateOnly Date, decimal Qty)> Split(DateOnly requested, decimal qty, decimal qtyBase, decimal availableBase, DateOnly? coveredOn)
    {
        if (availableBase <= 0m || availableBase >= qtyBase || coveredOn is not { } later || later <= requested || qtyBase <= 0m)
        {
            return [];
        }

        var scale = qty == decimal.Truncate(qty) ? 1m : 1000m;
        var first = Math.Floor(availableBase * qty / qtyBase * scale) / scale;
        return first <= 0m || first >= qty ? [] : [(requested, first), (later, qty - first)];
    }

    public static IReadOnlyList<DateOnly?> Calculate(IReadOnlyList<ProjectedAvailabilityDto> projected, decimal ownQty,
        IReadOnlyList<(DateOnly RequestedDate, decimal QtyBase)> schedules, short pickLeadDays, DateOnly today)
    {
        var days = projected.OrderBy(d => d.Day).ToList();
        var result = new DateOnly?[schedules.Count];
        var cumulative = 0m;
        foreach (var (s, i) in schedules.Select((s, i) => (s, i)).OrderBy(x => x.s.RequestedDate).ThenBy(x => x.i))
        {
            cumulative += s.QtyBase;
            var start = s.RequestedDate.AddDays(-pickLeadDays);
            if (start < today)
            {
                start = today;
            }

            var covering = days.FirstOrDefault(d => d.Day >= start && d.Projected + ownQty >= cumulative);
            if (covering is null)
            {
                result[i] = null;
                continue;
            }

            var promised = covering.Day.AddDays(pickLeadDays);
            result[i] = promised < s.RequestedDate ? s.RequestedDate : promised;
        }

        return result;
    }
}

/// <summary>Comanda calculata de server si avertizarile care nu blocheaza.</summary>
public sealed record OrderBuild(OrderSave Order, IReadOnlyList<string> Warnings);

/// <summary>
/// Construieste comanda de salvat (V3 3.4, 3.6), comuna ciornei si reviziei: propunerile din conditiile clientului si din portofoliu, lista si pretul de lista,
/// UM-ul si cantitatea de baza, cota de TVA, livrarile, gestiunea, avansul si prioritatea, totalurile si valorile in lei. Liniile din oferta copiaza pretul
/// ofertei (V2 regula 8); la revizie, liniile pastrate isi tin pretul.
/// </summary>
public sealed class OrderBuilder(IQuoteStore quoteStore, ISalesOrderStore store, ICustomerTermsProvider terms, ISalesAgentStore agents, IPriceEngine prices,
    IPrecisionService precision, IExchangeRateProvider rates, IWarehouseLookup warehouses, ICurrentContext context)
{
    public async Task<OrderBuild> BuildAsync(SaveSalesOrder request, int transactionTypeId, QuoteDetail? sourceQuote, SalesOrderDetail? previous, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var warnings = new List<string>();
        var itemKeys = request.Lines.Where(l => l.Kind == QuoteLineKind.Item && l.ItemVariantId is not null)
            .Select(l => (l.ItemVariantId!.Value, l.UomId)).Distinct().ToList();
        var data = await quoteStore.LoadLineDataAsync(companyId, request.PartnerId, request.DocDate, itemKeys, ct).ConfigureAwait(false);
        if (data.Partner is not { IsActive: true } partner)
        {
            throw SalesErrors.InvalidReference("Clientul nu există sau este inactiv.");
        }

        var settings = await store.LoadSettingsAsync(companyId, request.PartnerId, ct).ConfigureAwait(false);
        var effective = await terms.GetEffectiveAsync(companyId, request.PartnerId, ct).ConfigureAwait(false);
        if (!partner.IsCustomer)
        {
            warnings.Add("Partenerul nu are încă rolul de client: comanda nu se poate confirma până nu îl primește.");
        }

        if (effective.IsBlocked)
        {
            warnings.Add($"Clientul este blocat pentru comenzi noi ({effective.BlockReason ?? "fără motiv"}): comanda nu se poate confirma.");
        }

        var currency = (previous?.Header.CurrencyCode ?? sourceQuote?.Header.CurrencyCode ?? request.CurrencyCode ?? effective.CurrencyCode).ToUpperInvariant();

        int? priceListId;
        if (previous is not null)
        {
            priceListId = previous.Header.PriceListId;
        }
        else if (sourceQuote is not null)
        {
            priceListId = sourceQuote.Header.PriceListId;
        }
        else
        {
            var resolved = await prices.ResolvePriceListAsync(companyId, request.PartnerId, currency, ct).ConfigureAwait(false);
            priceListId = request.PriceListId ?? resolved;
            if (request.PriceListId is not null && request.PriceListId != resolved && !context.HasPermission(SalesPermissions.PriceChangeList))
            {
                throw new ErpException(ErpErrorKind.Forbidden, "SALES_PRICELIST_CHANGE_NOT_ALLOWED", "Schimbarea listei de prețuri cere dreptul Sales.Price.ChangeList.");
            }
        }

        var deliveryPointId = request.DeliveryPointId ?? previous?.Header.DeliveryPointId ?? sourceQuote?.Header.DeliveryPointId;
        var agentId = request.SalesAgentId;
        var proposal = await agents.ProposeAsync(companyId, request.PartnerId, deliveryPointId, context.UserId, request.DocDate, ct).ConfigureAwait(false);
        var keptAgent = previous?.Header.SalesAgentId ?? sourceQuote?.Header.SalesAgentId;
        if (agentId is null)
        {
            agentId = keptAgent ?? proposal.AgentId;
        }
        else if (agentId != proposal.AgentId && agentId != keptAgent && !context.HasPermission(SalesPermissions.DocumentChangeAgent))
        {
            throw new ErpException(ErpErrorKind.Forbidden, "SALES_AGENT_CHANGE_NOT_ALLOWED", "Schimbarea agentului propus cere dreptul Sales.Document.ChangeAgent.");
        }

        var warehouseId = request.WarehouseId ?? previous?.Header.WarehouseId ?? sourceQuote?.Header.WarehouseId ?? effective.DefaultWarehouseId
            ?? data.Settings.DefaultDeliveryWarehouseId
            ?? throw new ErpException(ErpErrorKind.Validation, "SALES_WAREHOUSE_INVALID", "Alegeți gestiunea de livrare a comenzii.");
        if (previous is null || warehouseId != previous.Header.WarehouseId)
        {
            await EnsureWarehouseAsync(warehouseId, companyId, ct).ConfigureAwait(false);
        }

        var paymentDays = request.PaymentTermDays ?? previous?.Header.PaymentTermDays ?? sourceQuote?.Header.PaymentTermDays ?? effective.PaymentTermDays;
        if (effective.CashOnly)
        {
            paymentDays = 0;
        }
        else if (paymentDays > 60)
        {
            warnings.Add("Termenul de plată depășește 60 de zile (Legea 72/2013).");
        }

        if (request.RequestedDate is { } requested && requested < request.DocDate)
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_REQUESTED_DATE_INVALID", "Data cerută nu poate fi înaintea datei comenzii.");
        }

        var quoteLines = sourceQuote?.Lines.Where(l => l.Kind == QuoteLineKind.Item).ToDictionary(l => l.Id) ?? [];
        var items = data.Items.ToDictionary(i => (i.ItemVariantId, i.RequestedUomId));
        var kept = previous?.Lines.Where(l => l.Kind == QuoteLineKind.Item).ToDictionary(l => l.LineNo) ?? [];
        var previousNos = previous?.Lines.Select(l => l.LineNo).ToHashSet() ?? [];
        var nextNo = previous?.Lines.Count > 0 ? previous.Lines.Max(l => l.LineNo) : (short)0;
        var company = await precision.ResolveAsync(companyId, null, priceListId, ct).ConfigureAwait(false);
        var defaultDate = request.RequestedDate ?? request.DocDate;
        var priceDate = previous?.Header.PriceDate ?? sourceQuote?.Header.PriceDate ?? request.DocDate;
        var checkedWarehouses = new HashSet<int> { warehouseId };

        var prepared = new List<Prepared>();
        var used = new HashSet<short>();
        foreach (var line in request.Lines)
        {
            short lineNo;
            if (previous is null)
            {
                lineNo = (short)(prepared.Count + 1);
            }
            else if (line.LineNo is { } n && previousNos.Contains(n) && used.Add(n))
            {
                lineNo = n;
            }
            else
            {
                do
                {
                    nextNo++;
                }
                while (previousNos.Contains(nextNo) || !used.Add(nextNo));

                lineNo = nextNo;
            }

            if (line.Kind == QuoteLineKind.Text)
            {
                prepared.Add(new Prepared(line, lineNo, null, null, [], 0, null));
                continue;
            }

            if (!items.TryGetValue((line.ItemVariantId!.Value, line.UomId), out var item))
            {
                throw SalesErrors.InvalidReference("O linie are o variantă de articol inexistentă.");
            }

            if (!item.IsActive)
            {
                throw new ErpException(ErpErrorKind.Validation, "SALES_VARIANT_NOT_SELLABLE", $"Varianta {item.VariantCode} este inactivă și nu se poate vinde.");
            }

            if (item.FactorToBase is not { } factor || factor <= 0)
            {
                throw new ErpException(ErpErrorKind.Validation, "SALES_LINE_QTY_INVALID", $"Unitatea de măsură a liniei {item.VariantCode} nu e în setul articolului.");
            }

            QuoteLineDto? quoteLine = null;
            if (line.QuoteLineId is { } qlId && (!quoteLines.TryGetValue(qlId, out quoteLine) || quoteLine.ItemVariantId != item.ItemVariantId))
            {
                throw SalesErrors.InvalidReference("Linia ofertei sursă nu este a ofertei comenzii sau are alt articol.");
            }

            if (line.WarehouseId is { } lineWarehouse && checkedWarehouses.Add(lineWarehouse))
            {
                await EnsureWarehouseAsync(lineWarehouse, companyId, ct).ConfigureAwait(false);
            }

            var itemPrecision = await precision.ResolveAsync(companyId, item.ItemId, priceListId, ct).ConfigureAwait(false);
            var qty = line.Qty!.Value;
            var qtyBase = Math.Round(qty * factor, itemPrecision.QuantityDecimals, itemPrecision.Rounding);
            var inputs = line.Schedules is { Count: > 0 } ? line.Schedules.OrderBy(s => s.RequestedDate).ToList() : [new SalesOrderScheduleInput(defaultDate, qty)];
            if (inputs.Sum(s => s.Qty) != qty)
            {
                throw new ErpException(ErpErrorKind.Validation, "SALES_SCHEDULE_QTY_MISMATCH", $"Suma livrărilor liniei {item.VariantCode} diferă de cantitatea ei.");
            }

            if (inputs.Any(s => s.RequestedDate < request.DocDate))
            {
                throw new ErpException(ErpErrorKind.Validation, "SALES_REQUESTED_DATE_INVALID", "O livrare cerută este înaintea datei comenzii.");
            }

            // Cantitatea de baza pe livrari: rotunjita pe fiecare, ultima ia diferenta, ca suma sa fie exact cea a liniei.
            var schedules = new List<OrderScheduleSave>(inputs.Count);
            var allocated = 0m;
            for (var i = 0; i < inputs.Count; i++)
            {
                var s = inputs[i];
                var b = i == inputs.Count - 1 ? qtyBase - allocated : Math.Round(s.Qty * factor, itemPrecision.QuantityDecimals, itemPrecision.Rounding);
                allocated += b;
                schedules.Add(new OrderScheduleSave((short)(i + 1), s.RequestedDate, s.Qty, b, s.PromisedDate, s.PromisedDate is not null));
            }

            prepared.Add(new Prepared(line, lineNo, item, qtyBase, schedules, itemPrecision.PriceDecimals, quoteLine));
        }

        // Pretul de lista: liniile din oferta si cele pastrate la revizie isi tin pretul; celelalte, un singur apel al motorului.
        var listPrices = new Dictionary<short, (decimal? Price, int? ListId, long? LineId)>();
        var toPrice = new List<Prepared>();
        foreach (var p in prepared.Where(p => p.Item is not null))
        {
            if (p.QuoteLine is { } ql && ql.UomId == p.Item!.UomId)
            {
                listPrices[p.LineNo] = (ql.ListPrice, priceListId, null);
            }
            else if (kept.TryGetValue(p.LineNo, out var old) && old.ItemVariantId == p.Item!.ItemVariantId && old.UomId == p.Item.UomId && old.ListPrice is not null)
            {
                listPrices[p.LineNo] = (old.ListPrice, priceListId, null);
            }
            else
            {
                toPrice.Add(p);
            }
        }

        if (toPrice.Count > 0 && priceListId is { } listId)
        {
            var priced = await prices.PriceAsync(new PriceRequest(companyId, request.PartnerId, deliveryPointId, SalesDocumentType.SalesOrder, transactionTypeId,
                listId, priceDate, currency, request.PaymentMethodId ?? effective.PaymentMethodId, agentId, context.UserId, null, [],
                [.. toPrice.Select(p => new PriceRequestLine(p.LineNo, p.Item!.ItemVariantId, p.Item.UomId, p.Input.Qty!.Value, p.Input.WarehouseId ?? warehouseId,
                    p.Schedules[0].RequestedDate, null, null, []))]), ct).ConfigureAwait(false);
            foreach (var l in priced.Lines)
            {
                listPrices[(short)l.LineKey] = (l.ListPrice, l.Source?.PriceListId, l.Source?.PriceListLineId);
            }
        }

        var calc = new List<QuoteCalcLine>(prepared.Count);
        var overriddenFlags = new List<bool>(prepared.Count);
        foreach (var p in prepared)
        {
            if (p.Item is null)
            {
                calc.Add(new QuoteCalcLine(false, 0m, null, null, 0m, 0m, null, true, false, 0));
                overriddenFlags.Add(false);
                continue;
            }

            var list = listPrices.TryGetValue(p.LineNo, out var lp) ? lp.Price : null;
            decimal? overridePrice;
            decimal discount;
            bool overridden;
            if (p.QuoteLine is { } ql && ql.UomId == p.Item.UomId && (p.Input.UnitPrice is null || p.Input.UnitPrice == ql.UnitPrice))
            {
                // Pretul ofertei (V2 regula 8): pretul unitar si discountul trimise clientului, fara drept de suprascriere.
                overridePrice = ql.UnitPrice;
                discount = ql.ManualDiscountPct;
                overridden = ql.IsPriceOverridden;
            }
            else
            {
                var fromList = list is { } value ? Math.Round(value * (1m - (p.Input.ManualDiscountPct / 100m)), p.PriceDecimals, company.Rounding) : (decimal?)null;
                overridden = p.Input.UnitPrice is { } written && written != fromList;
                var keptOverride = kept.TryGetValue(p.LineNo, out var old) && old.IsPriceOverridden && old.UnitPrice == p.Input.UnitPrice;
                if (overridden && !keptOverride && !context.HasPermission(SalesPermissions.PriceOverride))
                {
                    throw new ErpException(ErpErrorKind.Forbidden, "SALES_PRICE_OVERRIDE_NOT_ALLOWED", "Scrierea prețului pe linie cere dreptul Sales.Price.Override.");
                }

                overridePrice = overridden ? p.Input.UnitPrice : null;
                discount = overridden ? 0m : p.Input.ManualDiscountPct;
            }

            if (list is null && overridePrice is null)
            {
                warnings.Add($"Linia {p.LineNo} ({p.Item.VariantCode}) nu are preț în listă; scrieți prețul înainte de confirmare.");
            }

            calc.Add(new QuoteCalcLine(true, p.Input.Qty!.Value, list, overridePrice, discount, p.Item.VatPercent, null, true, false, p.PriceDecimals));
            overriddenFlags.Add(overridden);
        }

        var rate = currency == "RON" ? 1m : (await rates.GetRateAsync(currency, request.DocDate, ct).ConfigureAwait(false)).PerUnit;
        var (results, t) = QuoteCalculator.Calculate(calc, company, rate);
        var totals = new OrderTotals(t.ListAmount, t.DiscountAmount, t.NetAmount, t.VatAmount, t.TotalAmount, t.NetAmountRon,
            Math.Round(t.TotalAmount * rate, company.AmountDecimals, company.Rounding));

        var saved = new List<OrderLineSave>(prepared.Count);
        for (var i = 0; i < prepared.Count; i++)
        {
            var p = prepared[i];
            if (p.Item is null)
            {
                saved.Add(new OrderLineSave(p.LineNo, QuoteLineKind.Text, null, null, null, null, p.Input.Description!.Trim(), null, null, null, null, 0m, false, null,
                    null, 0m, 0m, null, null, null, null, []));
                continue;
            }

            var c = calc[i];
            var r = results[i];
            var src = listPrices.TryGetValue(p.LineNo, out var s) ? s : default;
            saved.Add(new OrderLineSave(p.LineNo, QuoteLineKind.Item, p.Item.ItemVariantId, p.Item.UomId, p.Input.Qty, p.QtyBase, Clean(p.Input.Description),
                c.ListPrice, src.ListId, src.LineId, r.UnitPrice, c.DiscountPct, overriddenFlags[i], p.Item.VatRateId, p.Item.VatPercent, r.NetAmount, r.VatAmount,
                p.Input.WarehouseId is { } lw && lw != warehouseId ? lw : null, p.QuoteLine?.Id, p.Item.CustomerItemCode, p.Input.MinShelfLifeDays, p.Schedules));
        }

        var order = new OrderSave(request.Id, transactionTypeId, previous?.Header.SourceQuoteId ?? sourceQuote?.Header.Id, request.DocDate, request.PartnerId,
            deliveryPointId, effective.PayerPartnerId, agentId, request.SalesChannelId ?? previous?.Header.SalesChannelId ?? effective.SalesChannelIdOrNull(),
            Clean(request.CustomerOrderRef), request.CustomerOrderDate, currency, rate, priceListId, priceDate, paymentDays,
            request.PaymentMethodId ?? previous?.Header.PaymentMethodId ?? sourceQuote?.Header.PaymentMethodId ?? effective.PaymentMethodId ?? data.Settings.DefaultPaymentMethodId,
            request.ShippingMethodId ?? previous?.Header.ShippingMethodId ?? sourceQuote?.Header.ShippingMethodId ?? effective.ShippingMethodId,
            Clean(request.Incoterm ?? sourceQuote?.Header.Incoterm)?.ToUpperInvariant(), Clean(request.IncotermPlace ?? sourceQuote?.Header.IncotermPlace),
            warehouseId, request.RequestedDate, request.AllowPartialDelivery ?? previous?.Header.AllowPartialDelivery ?? effective.AllowPartialDelivery,
            request.ReservationPriority ?? previous?.Header.ReservationPriority ?? settings.CustomerReservationPriority,
            request.AdvancePct ?? previous?.Header.AdvancePct ?? settings.CustomerRequiredAdvancePct ?? 0m, Clean(request.NoteToCustomer),
            Clean(request.NoteToWarehouse), Clean(request.InternalNote), totals, saved, request.RowVersion);
        return new OrderBuild(order, warnings);
    }

    private async Task EnsureWarehouseAsync(int warehouseId, int companyId, CancellationToken ct)
    {
        var warehouse = await warehouses.GetAsync(warehouseId, ct).ConfigureAwait(false);
        if (warehouse is null || warehouse.CompanyId != companyId || !warehouse.IsActive)
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_WAREHOUSE_INVALID", "Gestiunea de livrare nu există în firmă sau este inactivă.");
        }
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed record Prepared(SalesOrderLineInput Input, short LineNo, QuoteItemData? Item, decimal? QtyBase, IReadOnlyList<OrderScheduleSave> Schedules,
        byte PriceDecimals, QuoteLineDto? QuoteLine);
}

internal static class EffectiveTermsExtensions
{
    // Canalul de vanzare al clientului nu e (inca) in conditiile efective; comanda il primeste din cerere sau din revizia anterioara.
    public static int? SalesChannelIdOrNull(this EffectiveCustomerTerms terms) => null;
}
