using System.Globalization;
using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Sales.Application.Agents;
using Erp.Sales.Application.Orders;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.Quotes;

/// <summary>O linie pentru calcul: pretul de lista, pretul scris (gol = din lista si discount), discountul, cota, grupul de alternative si felul ei.</summary>
public sealed record QuoteCalcLine(bool IsItem, decimal Qty, decimal? ListPrice, decimal? OverridePrice, decimal DiscountPct, decimal VatPercent, string? Group,
    bool IsPrincipal, bool IsOptional, byte PriceDecimals);

public sealed record QuoteCalcResult(decimal? UnitPrice, decimal NetAmount, decimal VatAmount);

/// <summary>
/// Calculul ofertei (V3 3.1, 3.3, regulile 3–4; SP-13): pretul unitar = pretul scris sau pretul de lista minus discountul manual, rotunjit la precizia pretului;
/// valoarea = cantitate × pret, TVA-ul pe linie, ambele rotunjite la precizia sumelor. Totalul cuprinde liniile principale (fara optionale si fara alternativele
/// neprincipale); valoarea maxima posibila adauga optionalele si inlocuieste fiecare grup cu cea mai scumpa alternativa a lui.
/// </summary>
public static class QuoteCalculator
{
    public static (IReadOnlyList<QuoteCalcResult> Lines, QuoteTotals Totals) Calculate(IReadOnlyList<QuoteCalcLine> lines, PrecisionInfo amounts, decimal rateToRon)
    {
        CheckAlternatives(lines);
        var results = new List<QuoteCalcResult>(lines.Count);
        decimal list = 0m, net = 0m, vat = 0m, max = 0m;
        var groups = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in lines)
        {
            if (!l.IsItem)
            {
                results.Add(new QuoteCalcResult(null, 0m, 0m));
                continue;
            }

            var unit = l.OverridePrice ?? (l.ListPrice is { } lp
                ? Math.Round(lp * (1m - (l.DiscountPct / 100m)), l.PriceDecimals, amounts.Rounding)
                : null);
            var lineNet = unit is { } u ? Round(u * l.Qty, amounts) : 0m;
            var lineVat = Round(lineNet * l.VatPercent / 100m, amounts);
            results.Add(new QuoteCalcResult(unit, lineNet, lineVat));

            var group = string.IsNullOrWhiteSpace(l.Group) ? null : l.Group.Trim();
            if (group is not null)
            {
                groups[group] = Math.Max(groups.TryGetValue(group, out var m) ? m : 0m, lineNet);
            }
            else
            {
                max += lineNet;
            }

            if (l.IsOptional || (group is not null && !l.IsPrincipal))
            {
                continue;
            }

            net += lineNet;
            vat += lineVat;
            list += l.ListPrice is { } price ? Round(price * l.Qty, amounts) : lineNet;
        }

        max += groups.Values.Sum();
        var totals = new QuoteTotals(list, list - net, net, vat, net + vat, max, Round(net * rateToRon, amounts), Round(max * rateToRon, amounts));
        return (results, totals);
    }

    /// <summary>Fiecare grup are exact o alternativa principala; o linie optionala nu face parte dintr-un grup (52217).</summary>
    public static void CheckAlternatives(IReadOnlyList<QuoteCalcLine> lines)
    {
        foreach (var g in lines.Where(l => l.IsItem && !string.IsNullOrWhiteSpace(l.Group)).GroupBy(l => l.Group!.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            if (g.Count(l => l.IsPrincipal) != 1 || g.Any(l => l.IsOptional))
            {
                throw new ErpException(ErpErrorKind.Validation, "SALES_ALTERNATIVE_MULTIPLE",
                    $"Grupul de alternative {g.Key.ToUpperInvariant()} trebuie să aibă exact o alternativă principală și nicio linie opțională.");
            }
        }
    }

    private static decimal Round(decimal value, PrecisionInfo p) => Math.Round(value, p.AmountDecimals, p.Rounding);
}

/// <summary>Oferta calculata de server si avertizarile care nu blocheaza.</summary>
public sealed record QuoteBuild(QuoteSave Quote, IReadOnlyList<string> Warnings, IReadOnlyDictionary<short, bool> Stockable,
    DocumentPricingWrite? Pricing = null);

/// <summary>
/// Construieste oferta de salvat (V3 3.1, 3.3, 4.1), comuna ciornei si reviziei: propunerile din conditiile clientului si din portofoliu, lista si pretul de
/// lista din motorul de pret, UM-ul si cantitatea de baza, cota de TVA, livrarile, valabilitatea, rezervarea provizorie, totalurile si valorile in lei.
/// La revizie, liniile existente pastreaza pretul de lista trimis (pretul garantat, regula 2), afara de recalculare.
/// </summary>
public sealed class QuoteBuilder(IQuoteStore store, ICustomerTermsProvider terms, ISalesAgentStore agents, IPriceEngine prices, IPrecisionService precision,
    IExchangeRateProvider rates, IWarehouseLookup warehouses, ICurrentContext context, TimeProvider time, IDocumentPricingStore? pricingStore = null)
{
    private static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");

    /// <summary>Scrie discounturile si exceptiile ofertei salvate (V2 3.7–3.9) si intoarce versiunea noua; null fara preturi de scris.</summary>
    public async Task<byte[]?> WritePricingAsync(QuoteBuild build, long quoteId, CancellationToken ct) =>
        build?.Pricing is { } pricing && pricingStore is not null
            ? await pricingStore.WriteAsync(context.CompanyId, SalesDocumentType.SalesQuote, quoteId, pricing, ct).ConfigureAwait(false)
            : null;

    /// <param name="previous">Oferta salvata, la revizie (preturile ei se pastreaza); null la ciorna.</param>
    public async Task<QuoteBuild> BuildAsync(SaveQuote request, int transactionTypeId, QuoteDetail? previous, bool recalculatePrices, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var warnings = new List<string>();
        var itemKeys = request.Lines.Where(l => l.Kind == QuoteLineKind.Item && l.ItemVariantId is not null)
            .Select(l => (l.ItemVariantId!.Value, l.UomId)).Distinct().ToList();
        var data = await store.LoadLineDataAsync(companyId, request.PartnerId, request.DocDate, itemKeys, ct).ConfigureAwait(false);
        if (data.Partner is not { IsActive: true } partner)
        {
            throw SalesErrors.InvalidReference("Clientul nu există sau este inactiv.");
        }

        var settings = data.Settings;
        var effective = await terms.GetEffectiveAsync(companyId, request.PartnerId, ct).ConfigureAwait(false);
        if (!partner.IsCustomer)
        {
            warnings.Add("Partenerul nu are încă rolul de client (prospect): oferta se poate trimite, iar comanda din ea va cere rolul de client.");
        }

        if (effective.IsBlocked)
        {
            warnings.Add($"Clientul este blocat pentru comenzi noi ({effective.BlockReason ?? "fără motiv"}).");
        }

        var currency = (previous?.Header.CurrencyCode ?? request.CurrencyCode ?? effective.CurrencyCode).ToUpperInvariant();

        // Lista: cea a clientului dupa precedenta (V2 3.5); alta lista cere Sales.Price.ChangeList. La revizie ramane cea a ofertei.
        int? priceListId;
        if (previous is not null)
        {
            priceListId = previous.Header.PriceListId;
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

        var agentId = request.SalesAgentId;
        var proposal = await agents.ProposeAsync(companyId, request.PartnerId, request.DeliveryPointId, context.UserId, request.DocDate, ct).ConfigureAwait(false);
        if (agentId is null)
        {
            agentId = previous?.Header.SalesAgentId ?? proposal.AgentId;
        }
        else if (agentId != proposal.AgentId && agentId != previous?.Header.SalesAgentId && !context.HasPermission(SalesPermissions.DocumentChangeAgent))
        {
            throw new ErpException(ErpErrorKind.Forbidden, "SALES_AGENT_CHANGE_NOT_ALLOWED", "Schimbarea agentului propus cere dreptul Sales.Document.ChangeAgent.");
        }

        var warehouseId = request.WarehouseId ?? effective.DefaultWarehouseId ?? settings.DefaultDeliveryWarehouseId;
        if (previous is null || warehouseId != previous.Header.WarehouseId)
        {
            await SalesWarehouses.EnsureAsync(warehouses, warehouseId, companyId, "Gestiunea de livrare", ct).ConfigureAwait(false);
        }

        var paymentDays = request.PaymentTermDays ?? effective.PaymentTermDays;
        if (paymentDays > 60)
        {
            warnings.Add("Termenul de plată depășește 60 de zile (Legea 72/2013).");
        }

        var validUntil = request.ValidUntil ?? request.DocDate.AddDays(settings.QuoteValidityDays);
        var maxDays = request.Kind == QuoteKind.Framework ? 366 : settings.QuoteMaxValidityDays;
        if (validUntil < request.DocDate || validUntil > request.DocDate.AddDays(maxDays))
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_QUOTE_VALIDITY_INVALID",
                $"Valabilitatea ofertei este între data ofertei și {maxDays} de zile de la ea.");
        }

        if (request.TentativeReserve)
        {
            if (request.Kind == QuoteKind.Framework || !context.HasPermission(SalesPermissions.QuoteReserve))
            {
                throw new ErpException(ErpErrorKind.Forbidden, "SALES_TENTATIVE_NOT_ALLOWED",
                    "Rezervarea provizorie cere dreptul Sales.Quote.Reserve și nu se face pe o ofertă cadru.");
            }

            if (warehouseId is null)
            {
                throw new ErpException(ErpErrorKind.Validation, "SALES_WAREHOUSE_INVALID", "Rezervarea provizorie cere gestiunea de livrare.");
            }
        }

        if (request.RequestedDate is { } requested && requested < request.DocDate)
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_REQUESTED_DATE_INVALID", "Data cerută nu poate fi înaintea datei ofertei.");
        }

        var contact = request.ContactId is { } contactId ? data.Contacts.FirstOrDefault(c => c.Id == contactId) : null;
        if (request.ContactId is not null && contact is not { IsActive: true })
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_CONTACT_INVALID", "Persoana de contact nu este a clientului sau este inactivă.");
        }

        var email = Clean(request.QuoteEmail) ?? Clean(contact?.Email) ?? Clean(partner.Email);

        // Liniile: articolul, UM-ul si factorul, livrarile; pretul de lista din motor (sau cel trimis, la revizie).
        var items = data.Items.ToDictionary(i => (i.ItemVariantId, i.RequestedUomId));
        var kept = previous?.Lines.Where(l => l.Kind == QuoteLineKind.Item).ToDictionary(l => l.LineNo) ?? [];
        var nextNo = previous?.Lines.Count > 0 ? previous.Lines.Max(l => l.LineNo) : (short)0;
        var company = await precision.ResolveAsync(companyId, null, priceListId, ct).ConfigureAwait(false);
        var defaultDate = request.RequestedDate ?? request.DocDate;
        var priceDate = previous is not null && !recalculatePrices ? previous.Header.PriceDate : (previous is null ? request.DocDate : today);

        var prepared = new List<(QuoteLineInput Input, short LineNo, QuoteItemData? Item, decimal? QtyBase, IReadOnlyList<QuoteScheduleSave> Schedules, byte PriceDecimals)>();
        var used = new HashSet<short>();
        var previousNos = previous?.Lines.Select(l => l.LineNo).ToHashSet() ?? [];
        foreach (var line in request.Lines)
        {
            // Ciorna se renumeroteaza 1..n; la revizie liniile existente isi pastreaza numarul (rezervarile si comparatia), cele noi primesc numere noi.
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
                lineNo = NextFree(ref nextNo, used, previousNos);
            }
            if (line.Kind == QuoteLineKind.Text)
            {
                prepared.Add((line, lineNo, null, null, [], 0));
                continue;
            }

            if (!items.TryGetValue((line.ItemVariantId!.Value, line.UomId), out var item))
            {
                throw SalesErrors.InvalidReference("O linie are o variantă de articol inexistentă.");
            }

            if (!item.IsActive)
            {
                throw new ErpException(ErpErrorKind.Validation, "SALES_VARIANT_NOT_SELLABLE", $"Varianta {item.VariantCode} este inactivă și nu se poate oferta.");
            }

            if (item.FactorToBase is not { } factor || factor <= 0)
            {
                throw new ErpException(ErpErrorKind.Validation, "SALES_LINE_QTY_INVALID", $"Unitatea de măsură a liniei {item.VariantCode} nu e în setul articolului.");
            }

            var qty = line.Qty!.Value;
            IReadOnlyList<QuoteScheduleSave> schedules = line.Schedules is { Count: > 0 }
                ? [.. line.Schedules.OrderBy(s => s.RequestedDate).Select((s, i) => new QuoteScheduleSave((short)(i + 1), s.RequestedDate, s.Qty))]
                : [new QuoteScheduleSave(1, defaultDate, qty)];
            if (schedules.Sum(s => s.Qty) != qty)
            {
                throw new ErpException(ErpErrorKind.Validation, "SALES_SCHEDULE_QTY_MISMATCH",
                    $"Suma livrărilor liniei {item.VariantCode} diferă de cantitatea ei.");
            }

            if (schedules.Any(s => s.RequestedDate < request.DocDate))
            {
                throw new ErpException(ErpErrorKind.Validation, "SALES_REQUESTED_DATE_INVALID", "O livrare cerută este înaintea datei ofertei.");
            }

            var itemPrecision = await precision.ResolveAsync(companyId, item.ItemId, priceListId, ct).ConfigureAwait(false);
            prepared.Add((line, lineNo, item, Math.Round(qty * factor, itemPrecision.QuantityDecimals, itemPrecision.Rounding), schedules, itemPrecision.PriceDecimals));
        }

        // Pretul de lista: un singur apel al motorului pentru liniile noi (sau toate, la recalculare); liniile pastrate isi tin pretul de lista.
        var listPrices = new Dictionary<short, (decimal? Price, int? ListId, long? LineId)>();
        var toPrice = prepared.Where(p => p.Item is not null).Where(p => recalculatePrices || !KeepsPrice(kept, p.LineNo, p.Item!, p.Input)).ToList();
        foreach (var p in prepared.Where(p => p.Item is not null && !toPrice.Contains(p)))
        {
            var old = kept[p.LineNo];
            listPrices[p.LineNo] = (old.ListPrice, priceListId, null);
        }

        // Regulile de discount si exceptiile (V2 3.7–3.9): motorul primeste si discountul manual si pretul scris; liniile pastrate la revizie isi tin
        // discounturile si exceptiile salvate (pretul garantat).
        PricingResult? pricing = null;
        if (toPrice.Count > 0 && priceListId is { } listId)
        {
            pricing = await prices.PriceAsync(new PriceRequest(companyId, request.PartnerId, request.DeliveryPointId, SalesDocumentType.SalesQuote, transactionTypeId,
                listId, priceDate, currency, request.PaymentMethodId ?? effective.PaymentMethodId, agentId, context.UserId, null, [],
                [.. toPrice.Select(p => new PriceRequestLine(p.LineNo, p.Item!.ItemVariantId, p.Item.UomId, p.Input.Qty!.Value, warehouseId, p.Schedules[0].RequestedDate,
                    p.Input.ManualDiscountPct, p.Input.UnitPrice, []))]), ct).ConfigureAwait(false);
            foreach (var l in pricing.Lines.Where(l => l.ParentLineKey is null))
            {
                listPrices[(short)l.LineKey] = (l.ListPrice, l.Source?.PriceListId, l.Source?.PriceListLineId);
            }
        }

        var engine = pricing?.Lines.Where(l => l.ParentLineKey is null).ToDictionary(l => (short)l.LineKey) ?? [];

        var calc = new List<QuoteCalcLine>(prepared.Count);
        foreach (var p in prepared)
        {
            if (p.Item is null)
            {
                calc.Add(new QuoteCalcLine(false, 0m, null, null, 0m, 0m, null, true, false, 0));
                continue;
            }

            var list = listPrices.TryGetValue(p.LineNo, out var lp) ? lp.Price : null;
            var fromList = list is { } value ? Math.Round(value * (1m - (p.Input.ManualDiscountPct / 100m)), p.PriceDecimals, company.Rounding) : (decimal?)null;
            var overridden = p.Input.UnitPrice is { } written && written != fromList;
            var ruled = engine.TryGetValue(p.LineNo, out var e) && Pricing.EnginePrice.HasRules(e);
            if (ruled)
            {
                // Discounturile regulilor: pretul unitar calculat de motor; pretul scris de mana ramane al utilizatorului.
                overridden = e!.IsPriceOverridden;
            }

            if (overridden && !context.HasPermission(SalesPermissions.PriceOverride)
                && !(kept.TryGetValue(p.LineNo, out var old) && old.IsPriceOverridden && old.UnitPrice == p.Input.UnitPrice))
            {
                throw new ErpException(ErpErrorKind.Forbidden, "SALES_PRICE_OVERRIDE_NOT_ALLOWED", "Scrierea prețului pe linie cere dreptul Sales.Price.Override.");
            }

            if (list is null && p.Input.UnitPrice is null)
            {
                warnings.Add($"Linia {p.LineNo} ({p.Item.VariantCode}) nu are preț în listă; scrieți prețul înainte de trimitere.");
            }

            var group = string.IsNullOrWhiteSpace(p.Input.AlternativeGroup) ? null : p.Input.AlternativeGroup.Trim().ToUpperInvariant();
            calc.Add(new QuoteCalcLine(true, p.Input.Qty!.Value, list,
                ruled ? Pricing.EnginePrice.UnitPrice(e!, overridden ? 0m : p.Input.ManualDiscountPct, p.PriceDecimals, company.Rounding)
                    : overridden ? p.Input.UnitPrice : null,
                overridden ? 0m : p.Input.ManualDiscountPct, p.Item.VatPercent, group, group is null || p.Input.IsPrincipal, p.Input.IsOptional, p.PriceDecimals));
        }

        var rate = currency == "RON" ? 1m : (await rates.GetRateAsync(currency, request.DocDate, ct).ConfigureAwait(false)).PerUnit;
        var (results, totals) = QuoteCalculator.Calculate(calc, company, rate);

        var saved = new List<QuoteLineSave>(prepared.Count);
        var stockable = new Dictionary<short, bool>();
        for (var i = 0; i < prepared.Count; i++)
        {
            var (input, lineNo, item, qtyBase, schedules, _) = prepared[i];
            var c = calc[i];
            var r = results[i];
            if (item is null)
            {
                saved.Add(new QuoteLineSave(lineNo, QuoteLineKind.Text, null, null, null, null, input.Description!.Trim(), null, true, false, null, null, null, null, 0m,
                    false, null, null, 0m, 0m, null, Clean(input.LeadTimeText), []));
                continue;
            }

            stockable[lineNo] = item.IsStockable;
            var src = listPrices.TryGetValue(lineNo, out var s) ? s : default;
            saved.Add(new QuoteLineSave(lineNo, QuoteLineKind.Item, item.ItemVariantId, item.UomId, input.Qty, qtyBase, Clean(input.Description), c.Group,
                c.IsPrincipal, c.IsOptional, c.ListPrice, src.ListId, src.LineId, r.UnitPrice, c.DiscountPct, c.OverridePrice is not null, item.VatRateId,
                item.VatPercent, r.NetAmount, r.VatAmount, item.CustomerItemCode, Clean(input.LeadTimeText), schedules));
        }

        var quote = new QuoteSave(request.Id, transactionTypeId, request.Kind, request.DocDate, request.PartnerId, request.ContactId, email, request.DeliveryPointId,
            agentId, request.SalesChannelId ?? previous?.Header.SalesChannelId, Clean(request.CustomerRfqRef), request.CustomerRfqDate, request.RfqSource, currency,
            priceListId, priceDate, paymentDays, request.PaymentMethodId ?? effective.PaymentMethodId ?? settings.DefaultPaymentMethodId,
            request.ShippingMethodId ?? effective.ShippingMethodId, Clean(request.Incoterm)?.ToUpperInvariant(), Clean(request.IncotermPlace), warehouseId,
            request.RequestedDate, validUntil, request.TentativeReserve, request.NextFollowUpDate, Clean(request.NoteToCustomer), Clean(request.InternalNote), totals,
            saved, request.RowVersion);
        DocumentPricingWrite? toWrite = null;
        if (pricingStore is not null)
        {
            toWrite = await PricingAsync(pricing, previous, toPrice.Select(p => p.LineNo).ToHashSet(), saved, ct).ConfigureAwait(false);
            if (pricing is not null)
            {
                warnings.AddRange(pricing.Hints);
                if (pricing.Exceptions.Any(x => x.Kind != PriceExceptionKind.MissingPrice))
                {
                    warnings.Add(pricing.RequiredApprovalLevel > 0
                        ? $"Oferta are excepții de preț: trimiterea cere aprobarea de nivel {pricing.RequiredApprovalLevel}."
                        : "Oferta are excepții de preț blocate de politica de preț.");
                }
            }
        }

        return new QuoteBuild(quote, warnings, stockable, toWrite);
    }

    /// <summary>
    /// Preturile de scris: ale motorului pe liniile reevaluate; liniile pastrate la revizie (pretul garantat) isi tin discounturile, exceptiile si marja
    /// salvate. Nivelul cerut e cel mai mare dintre exceptiile care se pot aproba (1–3).
    /// </summary>
    private async Task<DocumentPricingWrite> PricingAsync(PricingResult? pricing, QuoteDetail? previous, HashSet<short> repriced,
        IReadOnlyList<QuoteLineSave> lines, CancellationToken ct)
    {
        var fresh = pricing is null ? new DocumentPricingWrite([], [], [], 0) : DocumentPricingWrite.From(pricing);
        var present = lines.Where(l => l.LineKind == QuoteLineKind.Item).Select(l => l.LineNo).ToHashSet();
        var discounts = fresh.Discounts.Where(d => d.LineNo is { } n && present.Contains(n)).ToList();
        var exceptions = fresh.Exceptions.Where(x => x.LineNo is { } n && present.Contains(n)).ToList();
        var priced = fresh.Lines.Where(l => present.Contains(l.LineNo)).ToList();
        if (previous is not null && pricingStore is not null
            && await pricingStore.GetAsync(context.CompanyId, SalesDocumentType.SalesQuote, previous.Header.Id, ct).ConfigureAwait(false) is { } old)
        {
            bool Kept(short? n) => n is { } k && present.Contains(k) && !repriced.Contains(k);
            discounts.AddRange(old.Discounts.Where(d => Kept(d.LineNo)));
            exceptions.AddRange(old.Exceptions.Where(x => Kept(x.LineNo)));
            priced.AddRange(old.Lines.Where(l => Kept(l.LineNo)));
        }

        var level = exceptions.Where(x => x.RequiredLevel is >= 1 and <= 3).Select(x => x.RequiredLevel).DefaultIfEmpty((byte)0).Max();
        return new DocumentPricingWrite(discounts, exceptions, priced, level);
    }

    /// <summary>Textul valorii pentru mesaje (lei, format romanesc).</summary>
    public static string Money(decimal value) => value.ToString("N2", Romanian);

    private static bool KeepsPrice(Dictionary<short, QuoteLineDto> kept, short lineNo, QuoteItemData item, QuoteLineInput input) =>
        kept.TryGetValue(lineNo, out var old) && old.ItemVariantId == item.ItemVariantId && old.UomId == item.UomId && old.ListPrice is not null && input.Qty > 0;

    private static short NextFree(ref short next, HashSet<short> used, HashSet<short> taken)
    {
        do
        {
            next++;
        }
        while (taken.Contains(next) || !used.Add(next));

        return next;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
