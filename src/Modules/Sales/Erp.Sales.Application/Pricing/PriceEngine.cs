using Erp.Core.Contracts;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.Pricing;

/// <summary>Rotunjirea cu o regula (V2 3.2): fara terminatie, multiplu de pas in sensul ales; cu terminatie, cel mai mic k × pas + terminatie ≥ p (in sus) sau cel mai mare ≤ p (in jos).</summary>
public static class PriceRounding
{
    public static decimal Apply(decimal price, decimal step, decimal? ending, RoundingDirection direction)
    {
        if (step <= 0)
        {
            return price;
        }

        if (ending is { } e)
        {
            var units = (price - e) / step;
            var k = direction == RoundingDirection.Down ? Math.Floor(units) : Math.Ceiling(units);
            return Math.Max(0m, (k * step) + e);
        }

        var ratio = price / step;
        var whole = direction switch
        {
            RoundingDirection.Up => Math.Ceiling(ratio),
            RoundingDirection.Down => Math.Floor(ratio),
            // NET-14, exceptie: regula de rotunjire a listei de preturi alege multiplul pasului cel mai apropiat (V2), nu zecimalele politicii
            _ => Math.Round(ratio, MidpointRounding.AwayFromZero),
        };
        return whole * step;
    }
}

/// <summary>O linie pentru sales.usp_Price_Resolve: cheia liniei, varianta, UM-ul (gol = de baza), cantitatea pe UM-ul liniei si data pretului.</summary>
public sealed record PriceLookup(int LineKey, int ItemVariantId, int? UomId, decimal Qty, DateOnly PriceDate);

/// <summary>Raspunsul procedurii pe o linie: factorul UM (gol = UM-ul nu e al articolului), cota de TVA la data pretului si linia gasita (pretul brut).</summary>
public sealed record ResolvedPriceLine(int LineKey, int? ItemId, decimal? UomFactor, decimal? BaseQty, decimal? VatPercent, long? PriceListLineId, byte? Depth,
    byte? TargetKind, decimal? Price, decimal? MinPrice);

/// <summary>O lista din lant (adancimea 0 = lista documentului): ajustarea fata de parintele ei, precizia si regula de rotunjire.</summary>
public sealed record PriceChainLevel(byte Depth, int PriceListId, string Code, string CurrencyCode, bool PricesIncludeVat, decimal ParentAdjustPct,
    byte? PricePrecision, decimal? RoundingStep, decimal? RoundingEnding, byte? RoundingDirection);

public sealed record PriceResolution(IReadOnlyList<ResolvedPriceLine> Lines, IReadOnlyList<PriceChainLevel> Chain);

/// <summary>Citirile motorului de pret (sales.usp_Price_Resolve, sales.usp_PriceList_ResolveForDocument).</summary>
public interface IPriceStore
{
    Task<PriceResolution> ResolveAsync(int companyId, int priceListId, IReadOnlyList<PriceLookup> lines, CancellationToken ct);

    Task<int?> ResolvePriceListAsync(int companyId, int partnerId, string currencyCode, CancellationToken ct);
}

/// <summary>
/// Motorul de pret (02.03, V2 3.4 si 3.7), partea V2.1: pretul de lista si pretul scris manual. Un singur apel la baza pentru toate liniile; calculul in C#:
/// ajustarea fiecarei liste coborand din lista unde s-a gasit linia spre lista documentului, rotunjita cu regula fiecarei liste copil (sau la precizia ei),
/// apoi TVA-ul (lista cu TVA pe document fara TVA sau invers, cu cota variantei la data pretului), factorul UM-ului liniei si cursul BNR al datei pretului
/// cand moneda listei difera de a documentului. Fiecare pas se rotunjeste la precizia listei. Linia fara pret ramane fara pret de lista si apare ca
/// exceptie „pret lipsa”, daca nu are pret scris manual (V2 3.4 pasul 8). Cu regulile de discount (V2.2, IDiscountStore) urmeaza calculul din 3.7:
/// discounturile, bonusul in marfa, discounturile pe document si verificarile (DiscountCalculator), cu costul din Stocuri (IStockValuationQuery).
/// </summary>
public sealed class PriceEngine(IPriceStore store, ISalesSettingsStore settings, IPrecisionService precision, IExchangeRateProvider rates,
    IDiscountStore? discounts = null, IStockValuationQuery? costs = null) : IPriceEngine
{
    public async Task<PricingResult> PriceAsync(PriceRequest request, CancellationToken ct) =>
        (await PriceDetailedAsync(request, ct).ConfigureAwait(false)).Result;

    public Task<int?> ResolvePriceListAsync(int companyId, int partnerId, string currencyCode, CancellationToken ct) =>
        store.ResolvePriceListAsync(companyId, partnerId, currencyCode.ToUpperInvariant(), ct);

    /// <summary>Rezultatul si lantul de liste citit (pentru ecranul „De unde vine pretul”, v2-06).</summary>
    public async Task<(PricingResult Result, IReadOnlyList<PriceChainLevel> Chain)> PriceDetailedAsync(PriceRequest request, CancellationToken ct)
    {
        var basis = (await settings.GetAsync(request.CompanyId, ct).ConfigureAwait(false)).PriceDateBasis;
        var lookups = request.Lines.Select(l => new PriceLookup(l.LineKey, l.ItemVariantId, l.UomId, l.Qty,
            basis == PriceDateBasis.RequestedDate && l.RequestedDate is { } requested ? requested : request.DocumentDate)).ToList();
        var resolution = await store.ResolveAsync(request.CompanyId, request.PriceListId, lookups, ct).ConfigureAwait(false);
        var chain = resolution.Chain.OrderBy(c => c.Depth).ToList();
        var list = chain[0];
        var resolved = resolution.Lines.ToDictionary(r => r.LineKey);
        var documentCurrency = request.CurrencyCode.ToUpperInvariant();

        var precisions = new Dictionary<int, PrecisionInfo>();
        var rateCache = new Dictionary<(string, DateOnly), decimal>();
        var lines = new List<PricedLineDto>(request.Lines.Count);
        var exceptions = new List<PriceExceptionDto>();
        decimal listAmount = 0m, netAmount = 0m, discountAmount = 0m;
        var calc = new List<CalcLine>(request.Lines.Count);
        var sources = new Dictionary<int, (PriceSourceDto? Source, decimal Factor, int? WarehouseId)>();
        PrecisionInfo? amounts = null;

        foreach (var (line, lookup) in request.Lines.Zip(lookups))
        {
            var r = resolved[line.LineKey];
            if (r.ItemId is not { } itemId)
            {
                throw SalesErrors.InvalidReference($"Varianta {line.ItemVariantId} nu există.");
            }

            if (r.UomFactor is not { } factor)
            {
                throw new ErpException(ErpErrorKind.Validation, "SALES_UOM_NOT_IN_ITEM_SET", "Unitatea de măsură a liniei nu e în setul articolului.");
            }

            var prec = await PrecisionFor(request.CompanyId, itemId, list, precisions, ct).ConfigureAwait(false);
            decimal? listPrice = null;
            PriceSourceDto? source = null;
            if (r.Price is { } raw && r.Depth is { } depth)
            {
                var price = raw;
                var cumulative = 1m;
                for (var d = depth - 1; d >= 0; d--)
                {
                    var level = chain[d];
                    var adjust = 1m + (level.ParentAdjustPct / 100m);
                    cumulative *= adjust;
                    price = RoundWithList(price * adjust, level, prec);
                }

                if (list.PricesIncludeVat != request.DocumentPricesIncludeVat && r.VatPercent is { } vat && vat != 0m)
                {
                    var vatFactor = 1m + (vat / 100m);
                    price = precision.RoundPrice(list.PricesIncludeVat ? price / vatFactor : price * vatFactor, prec);
                }

                price = precision.RoundPrice(price * factor, prec);

                decimal? rate = null;
                if (!string.Equals(list.CurrencyCode, documentCurrency, StringComparison.Ordinal))
                {
                    rate = await RateAsync(list.CurrencyCode, lookup.PriceDate, rateCache, ct).ConfigureAwait(false)
                        / await RateAsync(documentCurrency, lookup.PriceDate, rateCache, ct).ConfigureAwait(false);
                    price = precision.RoundPrice(price * rate.Value, prec);
                }

                listPrice = price;
                source = new PriceSourceDto(chain[depth].PriceListId, r.PriceListLineId!.Value, (PriceTargetKind)r.TargetKind!.Value, depth,
                    Indicator.Round((cumulative - 1m) * 100m, 4), rate is not null, rate, lookup.PriceDate, r.BaseQty ?? line.Qty, factor, r.VatPercent);
            }

            if (discounts is not null)
            {
                calc.Add(new CalcLine(line.LineKey, line.ItemVariantId, line.Qty, r.BaseQty ?? line.Qty, listPrice, line.ManualDiscountPct, line.OverrideUnitPrice,
                    line.OptionalRuleIds, null, r.MinPrice, prec.PriceDecimals));
                sources[line.LineKey] = (source, factor, line.WarehouseId);
                amounts ??= prec;
                continue;
            }

            var unitPrice = line.OverrideUnitPrice ?? listPrice;
            var net = unitPrice is { } u ? precision.RoundAmount(u * line.Qty, prec) : 0m;
            if (listPrice is { } lp)
            {
                var gross = precision.RoundAmount(lp * line.Qty, prec);
                listAmount += gross;
                discountAmount += gross - net;
            }
            else if (line.OverrideUnitPrice is null)
            {
                exceptions.Add(new PriceExceptionDto(line.LineKey, PriceExceptionKind.MissingPrice, 0m, 0m, 0));
            }

            netAmount += net;
            lines.Add(new PricedLineDto(line.LineKey, null, listPrice, source, [], unitPrice, net, null, null, DiscountPresentation.IncludedInPrice,
                line.OverrideUnitPrice is not null, r.MinPrice));
        }

        if (discounts is null)
        {
            return (new PricingResult(lines, [], listAmount, discountAmount, netAmount, exceptions, 0, []), chain);
        }

        // V2.2: regulile candidate si politica (un apel), costul din Stocuri (un apel), apoi calculul din 3.7 in C#.
        var candidates = await discounts.CandidatesAsync(request, ct).ConfigureAwait(false);
        var keys = calc.Where(c => sources[c.LineKey].WarehouseId is not null).Select(c => (sources[c.LineKey].WarehouseId!.Value, c.ItemVariantId)).Distinct().ToList();
        var unitCosts = costs is null || keys.Count == 0 ? []
            : (await costs.GetUnitCostsAsync(request.CompanyId, keys, request.DocumentDate, ct).ConfigureAwait(false))
                .ToDictionary(c => (c.WarehouseId, c.ItemVariantId), c => c.UnitCost);
        var withCosts = calc.Select(c => sources[c.LineKey].WarehouseId is { } wh && unitCosts.TryGetValue((wh, c.ItemVariantId), out var cost)
            ? c with { UnitCostRon = PrecisionRounding.Stored(cost * sources[c.LineKey].Factor) } : c).ToList();
        // Cursul serveste numai comparatiei cu costul (in lei): fara cost, un document in valuta nu cere curs.
        var toRon = withCosts.Exists(c => c.UnitCostRon is not null) ? await RateAsync(documentCurrency, request.DocumentDate, rateCache, ct).ConfigureAwait(false) : 1m;
        var money = amounts ?? await precision.ResolveAsync(request.CompanyId, null, null, ct).ConfigureAwait(false);
        var calculated = DiscountCalculator.Calculate(new CalcRequest(withCosts, request.HeaderManualDiscountPct, request.HeaderOptionalRuleIds, toRon,
            money.AmountDecimals, money.Rounding),
            request.LineDiscountsOnly ? [.. candidates.Rules.Where(r => r.Level == DiscountLevel.Line)] : candidates.Rules, candidates.Policy);
        var result = calculated with
        {
            Lines = [.. calculated.Lines.Select(l => l.ParentLineKey is null && sources.TryGetValue(l.LineKey, out var src) ? l with { Source = src.Source } : l)],
        };
        return (result, chain);
    }

    private decimal RoundWithList(decimal price, PriceChainLevel level, PrecisionInfo prec) =>
        level.RoundingStep is { } step
            ? PriceRounding.Apply(price, step, level.RoundingEnding, (RoundingDirection)(level.RoundingDirection ?? 1))
            : precision.RoundPrice(price, prec);

    private async Task<PrecisionInfo> PrecisionFor(int companyId, int itemId, PriceChainLevel list, Dictionary<int, PrecisionInfo> cache, CancellationToken ct)
    {
        if (!cache.TryGetValue(itemId, out var info))
        {
            info = await precision.ResolveAsync(companyId, itemId, list.PriceListId, ct).ConfigureAwait(false);
            if (list.PricePrecision is { } decimals)
            {
                info = info with { PriceDecimals = decimals };
            }

            cache[itemId] = info;
        }

        return info;
    }

    private async Task<decimal> RateAsync(string currency, DateOnly date, Dictionary<(string, DateOnly), decimal> cache, CancellationToken ct)
    {
        if (string.Equals(currency, "RON", StringComparison.Ordinal))
        {
            return 1m;
        }

        if (!cache.TryGetValue((currency, date), out var rate))
        {
            rate = (await rates.GetRateAsync(currency, date, ct).ConfigureAwait(false)).PerUnit;
            cache[(currency, date)] = rate;
        }

        return rate;
    }
}
