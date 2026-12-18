using Erp.Core.Contracts;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.Pricing;

// Vanzari V2.2 (02.03, V2 3.6–3.9): calculul discounturilor, al bonusului in marfa, al discounturilor pe document si al verificarilor de pret, pur
// (fara baza de date), identic in ecran si la validare. Datele vin din sales.usp_DiscountRule_Candidates si din costul Stocurilor.

/// <summary>Pragul unei reguli: cantitate in UM de baza sau valoare, dupa TierBasis.</summary>
public sealed record DiscountTier(decimal Threshold, decimal Value);

/// <summary>
/// O regula candidata: activa la data pretului si potrivita clientului, documentului si modalitatii de plata. LineKeys = liniile ale caror articole
/// indeplinesc conditiile pe articol. UserCanAdd = rolul utilizatorului e in lista regulii optionale.
/// </summary>
public sealed record DiscountRuleData(int Id, string Code, string Name, DiscountKind Kind, DiscountLevel Level, DiscountCalc Calc, decimal? Value, bool IsEditable,
    decimal? MaxValue, byte? TierBasis, bool IsPromotion, string? ExclusiveGroup, short Priority, DiscountPresentation? Presentation, decimal? MinDocumentAmount,
    decimal? BuyQty, int? FreeItemVariantId, decimal? FreeQty, decimal? MaxFreeQty, bool UserCanAdd, IReadOnlyList<DiscountTier> Tiers, IReadOnlySet<int> LineKeys);

/// <summary>Limitele unui nivel de aprobare (SalesApprovalRule, Kind 1): goale = fara limita; MinMarginPct = marja pana la care nivelul poate aproba.</summary>
public sealed record ApprovalLevelLimit(byte Level, decimal? MaxManualDiscountPct, decimal? MaxTotalDiscountPct, decimal? MinMarginPct, bool AllowBelowCost);

/// <summary>
/// Setarile de pret ale firmei (V2 3.10) si plafonul autorului: AuthorManualCapPct = plafonul agentului sau al rolului (null = fara plafon);
/// Levels = nivelurile de aprobare 1–3 (cele mai permisive limite ale fiecarui nivel).
/// </summary>
public sealed record PricingPolicy(byte LineDiscountCombination, bool PromotionsExclusive, DiscountPresentation DefaultPresentation, decimal MaxTotalDiscountPct,
    decimal MinMarginPct, byte BelowMarginAction, byte BelowCostAction, bool AuthorIsAdmin, decimal? AuthorManualCapPct, IReadOnlyList<ApprovalLevelLimit> Levels)
{
    public static PricingPolicy Default { get; } = new(1, true, DiscountPresentation.ShownOnLine, 30m, 8m, 2, 2, false, null, []);
}

/// <summary>O linie de calculat: pretul de lista pe UM-ul liniei, costul unitar in lei pe UM-ul liniei (null = necunoscut), precizia pretului.</summary>
public sealed record CalcLine(int LineKey, int ItemVariantId, decimal Qty, decimal BaseQty, decimal? ListPrice, decimal? ManualDiscountPct, decimal? OverrideUnitPrice,
    IReadOnlyList<int> OptionalRuleIds, decimal? UnitCostRon, decimal? MinPrice, byte PriceDecimals);

public sealed record CalcRequest(IReadOnlyList<CalcLine> Lines, decimal? HeaderManualDiscountPct, IReadOnlyList<int> HeaderOptionalRuleIds, decimal RateToRon,
    byte AmountDecimals, MidpointRounding Rounding);

public static class DiscountCalculator
{
    /// <summary>RequiredLevel al unei exceptii care nu se aproba: marja sub minim cu blocare (52113), pret sub cost cu blocare (52114).</summary>
    public const byte Blocked = byte.MaxValue;

    public const string ManualCode = "MANUAL";

    public const string ManualPriceCode = "MANUAL-PRET";

    public static PricingResult Calculate(CalcRequest request, IReadOnlyList<DiscountRuleData> rules, PricingPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(policy);
        decimal Money(decimal v) => PrecisionRounding.Round(v, request.AmountDecimals, request.Rounding);
        var byId = rules.ToDictionary(r => r.Id);
        var hints = new List<string>();
        var exceptions = new List<PriceExceptionDto>();
        var work = new List<Work>(request.Lines.Count);
        var bonus = new List<PricedLineDto>();
        var documentListValue = request.Lines.Sum(l => l.ListPrice is { } p ? Money(p * l.Qty) : 0m);
        var freeGranted = new Dictionary<int, decimal>();

        foreach (var line in request.Lines)
        {
            var w = new Work(line);
            work.Add(w);
            if (line.ListPrice is not { } list)
            {
                // Fara pret de lista: doar pretul scris de mana (V2 3.9, exceptia 5).
                w.UnitPrice = line.OverrideUnitPrice;
                w.Overridden = line.OverrideUnitPrice is not null;
                w.Net = line.OverrideUnitPrice is { } written ? Money(written * line.Qty) : 0m;
                if (line.OverrideUnitPrice is null)
                {
                    exceptions.Add(new PriceExceptionDto(line.LineKey, PriceExceptionKind.MissingPrice, 0m, 0m, 0));
                }

                continue;
            }

            // 2. Discounturile automate pe linie: promotiile exclusive, apoi cea mai avantajoasa din fiecare grup de exclusivitate.
            var auto = rules.Where(r => r.Kind == DiscountKind.Automatic && r.Level == DiscountLevel.Line && r.Calc is DiscountCalc.Percent or DiscountCalc.AmountPerUnit
                    && r.LineKeys.Contains(line.LineKey))
                .Select(r => (Rule: r, Value: ValueOf(r, line, request.Lines, documentListValue, Money)))
                .Where(x => x.Value is > 0m).Select(x => (x.Rule, Value: x.Value!.Value)).ToList();
            if (policy.PromotionsExclusive && auto.Any(x => x.Rule.IsPromotion))
            {
                auto = [.. auto.Where(x => x.Rule.IsPromotion)];
            }

            auto = [.. auto.GroupBy(x => x.Rule.ExclusiveGroup ?? $"#{x.Rule.Id}", StringComparer.Ordinal)
                .Select(g => g.OrderByDescending(x => UnitDiscount(x.Rule, x.Value, list)).ThenBy(x => x.Rule.Priority).ThenBy(x => x.Rule.Id).First())];

            // 3. Discounturile optionale alese de utilizator.
            var optional = new List<(DiscountRuleData Rule, decimal Value)>();
            foreach (var id in line.OptionalRuleIds.Distinct())
            {
                if (!byId.TryGetValue(id, out var rule) || rule.Kind != DiscountKind.Optional || rule.Level != DiscountLevel.Line || !rule.UserCanAdd
                    || !rule.LineKeys.Contains(line.LineKey) || rule.Calc is not (DiscountCalc.Percent or DiscountCalc.AmountPerUnit))
                {
                    throw NotAllowed();
                }

                if (ValueOf(rule, line, request.Lines, documentListValue, Money) is { } value and > 0m)
                {
                    optional.Add((rule, value));
                }
            }

            var price = list;
            short sequence = 0;
            foreach (var group in new[] { auto, optional })
            {
                var start = price;
                foreach (var (rule, value) in group.OrderBy(x => x.Rule.Priority).ThenBy(x => x.Rule.Id))
                {
                    // Cascada: fiecare pe pretul ramas; insumare: procentele pe pretul de la inceputul grupului.
                    var basis = policy.LineDiscountCombination == 2 ? start : price;
                    var amount = Math.Min(price, rule.Calc == DiscountCalc.Percent ? basis * value / 100m : value);
                    var pct = rule.Calc == DiscountCalc.Percent ? value : (basis > 0m ? Indicator.Round(amount / basis * 100m, 4) : 0m);
                    price -= amount;
                    w.Discounts.Add(new AppliedDiscountDto(rule.Id, rule.Code, DiscountLevel.Line, rule.Calc, pct, amount, Money(amount * line.Qty), ++sequence,
                        rule.IsPromotion, false));
                    w.Presentation ??= rule.Presentation;
                }
            }

            // 4. Discountul manual, ultimul in cascada; pretul scris de mana devine discountul echivalent („manual, din pret", V2 3.5).
            var beforeManual = price;
            var manual = Math.Clamp(line.ManualDiscountPct ?? 0m, 0m, 100m);
            var calculated = PrecisionRounding.Round(beforeManual * (1m - (manual / 100m)), line.PriceDecimals, request.Rounding);
            if (line.OverrideUnitPrice is { } over && over != calculated)
            {
                w.Overridden = true;
                w.UnitPrice = over;
                w.ManualPct = beforeManual > 0m ? Indicator.Round(Math.Max(0m, (beforeManual - over) / beforeManual * 100m), 4) : 0m;
                if (w.ManualPct > 0m)
                {
                    w.Discounts.Add(new AppliedDiscountDto(null, ManualPriceCode, DiscountLevel.Line, DiscountCalc.Percent, w.ManualPct, beforeManual - over,
                        Money((beforeManual - over) * line.Qty), ++sequence, false, true));
                }
            }
            else
            {
                w.UnitPrice = calculated;
                w.ManualPct = manual;
                if (manual > 0m)
                {
                    w.Discounts.Add(new AppliedDiscountDto(null, ManualCode, DiscountLevel.Line, DiscountCalc.Percent, manual, beforeManual - calculated,
                        Money((beforeManual - calculated) * line.Qty), ++sequence, false, true));
                }
            }

            w.Net = Money(w.UnitPrice!.Value * line.Qty);

            // 5. Bonusul in marfa, dupa cantitatea finala a liniei sursa; plafonul MaxFreeQty e pe document.
            foreach (var rule in rules.Where(r => r.Kind == DiscountKind.Automatic && r.Calc == DiscountCalc.FreeGoods && r.LineKeys.Contains(line.LineKey)
                         && r.BuyQty is > 0m && r.FreeQty is > 0m).OrderBy(r => r.Priority).ThenBy(r => r.Id))
            {
                var free = FreeGoods.Earned(line.BaseQty, rule.BuyQty!.Value, rule.FreeQty!.Value);
                if (rule.MaxFreeQty is { } cap)
                {
                    free = Math.Min(free, Math.Max(0m, cap - freeGranted.GetValueOrDefault(rule.Id)));
                }

                if (free <= 0m)
                {
                    continue;
                }

                freeGranted[rule.Id] = freeGranted.GetValueOrDefault(rule.Id) + free;
                var same = rule.FreeItemVariantId is null || rule.FreeItemVariantId == line.ItemVariantId;
                var factor = line.Qty > 0m ? line.BaseQty / line.Qty : 1m;
                var baseList = same && factor > 0m ? PrecisionRounding.Stored(list / factor) : (decimal?)null;
                if (same)
                {
                    w.BonusBaseQty += free;
                }

                bonus.Add(new PricedLineDto(-(bonus.Count + 1), line.LineKey, baseList, null,
                    [new AppliedDiscountDto(rule.Id, rule.Code, DiscountLevel.Line, DiscountCalc.FreeGoods, 100m, baseList ?? 0m, Money((baseList ?? 0m) * free), 1,
                        rule.IsPromotion, false)],
                    0m, 0m, null, null, rule.Presentation ?? policy.DefaultPresentation, false, null, 0m, free, rule.FreeItemVariantId ?? line.ItemVariantId));
            }
        }

        // 6. Discounturile pe document: automate, optionale, apoi manualul; in cascada, repartizate proportional pe liniile eligibile.
        var header = new List<AppliedDiscountDto>();
        var priced = work.Where(w => w.UnitPrice is not null && w.Net > 0m).ToList();
        var documentNet = priced.Sum(w => w.Net);
        short headerSequence = 0;
        var automatic = rules.Where(r => r.Kind == DiscountKind.Automatic && r.Level == DiscountLevel.Document
                && r.Calc is DiscountCalc.Percent or DiscountCalc.AmountPerDocument)
            .GroupBy(r => r.ExclusiveGroup ?? $"#{r.Id}", StringComparer.Ordinal)
            .Select(g => g.OrderByDescending(r => DocumentAmount(r, priced, request.Lines, documentNet, Money)).ThenBy(r => r.Priority).ThenBy(r => r.Id).First())
            .OrderBy(r => r.Priority).ThenBy(r => r.Id).ToList();
        var chosen = new List<DiscountRuleData>();
        foreach (var id in request.HeaderOptionalRuleIds.Distinct())
        {
            if (!byId.TryGetValue(id, out var rule) || rule.Kind != DiscountKind.Optional || rule.Level != DiscountLevel.Document || !rule.UserCanAdd)
            {
                throw NotAllowed();
            }

            chosen.Add(rule);
        }

        foreach (var rule in automatic.Concat(chosen.OrderBy(r => r.Priority).ThenBy(r => r.Id)))
        {
            if (rule.MinDocumentAmount is { } minimum && documentNet < minimum)
            {
                hints.Add($"{rule.Code}: nu se aplică, valoarea netă e sub {minimum:0.##}.");
                continue;
            }

            var eligible = priced.Where(w => w.CurrentNet > 0m && (rule.LineKeys.Count == 0 || rule.LineKeys.Contains(w.Line.LineKey))).ToList();
            var amount = DocumentAmount(rule, eligible, request.Lines, documentNet, Money);
            if (amount > 0m)
            {
                var basis = eligible.Sum(w => w.CurrentNet);
                Allocate(eligible, amount, false, Money);
                header.Add(new AppliedDiscountDto(rule.Id, rule.Code, DiscountLevel.Document, rule.Calc, Indicator.Round(amount / basis * 100m, 4), 0m, amount,
                    ++headerSequence, rule.IsPromotion, false));
            }
        }

        if (request.HeaderManualDiscountPct is { } headerManual and > 0m)
        {
            var eligible = priced.Where(w => w.CurrentNet > 0m).ToList();
            var amount = Money(eligible.Sum(w => w.CurrentNet) * Math.Min(headerManual, 100m) / 100m);
            if (amount > 0m)
            {
                Allocate(eligible, amount, true, Money);
                header.Add(new AppliedDiscountDto(null, ManualCode, DiscountLevel.Document, DiscountCalc.Percent, headerManual, 0m, amount, ++headerSequence, false,
                    true));
            }
        }

        // 7–8. Valorile finale si verificarile (V2 3.8, 3.9).
        var lines = new List<PricedLineDto>(work.Count + bonus.Count);
        decimal listAmount = 0m, netAmount = 0m;
        foreach (var w in work)
        {
            var line = w.Line;
            var finalNet = w.CurrentNet;
            decimal? margin = null;
            if (line.ListPrice is { } list && w.UnitPrice is { } unit && line.Qty > 0m)
            {
                var listValue = Money(list * line.Qty);
                listAmount += listValue;
                var manualPct = Indicator.Round(w.ManualPct + (w.Net > 0m ? w.HeaderManual / w.Net * 100m : 0m), 4);
                if (!policy.AuthorIsAdmin && policy.AuthorManualCapPct is { } cap && manualPct > cap)
                {
                    exceptions.Add(new PriceExceptionDto(line.LineKey, PriceExceptionKind.ManualDiscountCap, manualPct, cap,
                        LevelFor(policy, l => l.MaxManualDiscountPct is not { } max || max >= manualPct)));
                }

                var totalPct = listValue > 0m ? Indicator.Round((listValue - finalNet) / listValue * 100m, 4) : 0m;
                if (totalPct > policy.MaxTotalDiscountPct)
                {
                    exceptions.Add(new PriceExceptionDto(line.LineKey, PriceExceptionKind.TotalDiscountCap, totalPct, policy.MaxTotalDiscountPct,
                        LevelFor(policy, l => l.MaxTotalDiscountPct is not { } max || max >= totalPct)));
                }

                var unitRon = finalNet / line.Qty * request.RateToRon;
                var belowMargin = false;
                if (line.UnitCostRon is { } cost)
                {
                    // Marja combinata cu bonusul in marfa al liniei (V2 3.9); costul bonusului e al aceluiasi articol, pe UM de baza.
                    var netRon = finalNet * request.RateToRon;
                    var factor = line.BaseQty / line.Qty;
                    var costTotal = (cost * line.Qty) + (factor > 0m ? cost / factor * w.BonusBaseQty : 0m);
                    margin = netRon > 0m ? Indicator.Round((netRon - costTotal) / netRon * 100m, 4) : (costTotal > 0m ? -100m : null);
                    if (unitRon < cost)
                    {
                        exceptions.Add(new PriceExceptionDto(line.LineKey, PriceExceptionKind.BelowCost, PrecisionRounding.Stored(unitRon), cost,
                            policy.BelowCostAction == 3 ? Blocked : LevelFor(policy, l => l.AllowBelowCost)));
                        belowMargin = true;
                    }
                    else if (margin is { } m && m < policy.MinMarginPct)
                    {
                        belowMargin = true;
                        AddMargin(line.LineKey, m, policy.MinMarginPct, LevelFor(policy, l => l.MinMarginPct is not { } min || min <= m));
                    }
                }

                if (!belowMargin && line.MinPrice is { } minPrice && unit < minPrice)
                {
                    AddMargin(line.LineKey, unit, minPrice, LevelFor(policy, _ => true));
                }
            }

            netAmount += finalNet;
            lines.Add(new PricedLineDto(line.LineKey, null, line.ListPrice, null, w.Discounts, w.UnitPrice, finalNet, line.UnitCostRon, margin,
                w.Presentation ?? policy.DefaultPresentation, w.Overridden, line.MinPrice, w.HeaderDiscount, line.Qty, line.ItemVariantId));
            lines.AddRange(bonus.Where(b => b.ParentLineKey == line.LineKey));
        }

        listAmount += bonus.Sum(b => b.Discounts[0].Amount);
        var required = exceptions.Where(e => e.RequiredLevel != Blocked).Select(e => e.RequiredLevel).DefaultIfEmpty((byte)0).Max();
        return new PricingResult(lines, header, listAmount, listAmount - netAmount, netAmount, exceptions, required, hints);

        void AddMargin(int lineKey, decimal value, decimal limit, byte level)
        {
            switch (policy.BelowMarginAction)
            {
                case 1:
                    hints.Add($"Linia {lineKey}: marjă sub minim.");
                    break;
                case 3:
                    exceptions.Add(new PriceExceptionDto(lineKey, PriceExceptionKind.BelowMargin, value, limit, Blocked));
                    break;
                default:
                    exceptions.Add(new PriceExceptionDto(lineKey, PriceExceptionKind.BelowMargin, value, limit, level));
                    break;
            }
        }
    }

    /// <summary>Rabatul pe rulaj (V2 3.11): retroactiv, procentul pragului atins pe tot rulajul; altfel in trepte, doar peste fiecare prag.</summary>
    public static (decimal TierPct, decimal Rebate) Rebate(decimal turnover, IReadOnlyList<DiscountTier> tiers, bool retroactive, int decimals = 2,
        MidpointRounding rounding = MidpointRounding.AwayFromZero)
    {
        ArgumentNullException.ThrowIfNull(tiers);
        var reached = tiers.Where(t => t.Threshold <= turnover).OrderBy(t => t.Threshold).ToList();
        if (reached.Count == 0)
        {
            return (0m, 0m);
        }

        if (retroactive)
        {
            return (reached[^1].Value, PrecisionRounding.Round(turnover * reached[^1].Value / 100m, decimals, rounding));
        }

        var total = 0m;
        for (var i = 0; i < reached.Count; i++)
        {
            var upper = i + 1 < reached.Count ? reached[i + 1].Threshold : turnover;
            total += (upper - reached[i].Threshold) * reached[i].Value / 100m;
        }

        return (reached[^1].Value, PrecisionRounding.Round(total, decimals, rounding));
    }

    /// <summary>Cel mai mic nivel de aprobare (de la 1) care acopera exceptia; daca niciunul, cel mai mare definit; fara niveluri, 1. Administratorul: 0.</summary>
    private static byte LevelFor(PricingPolicy policy, Func<ApprovalLevelLimit, bool> covers)
    {
        if (policy.AuthorIsAdmin)
        {
            return 0;
        }

        var levels = policy.Levels.Where(l => l.Level >= 1).OrderBy(l => l.Level).ToList();
        return levels.Count == 0 ? (byte)1 : levels.Where(covers).Select(l => (byte?)l.Level).FirstOrDefault() ?? levels[^1].Level;
    }

    /// <summary>Valoarea regulii pe linie: cea fixa sau cea a pragului cel mai mare atins (pe toata cantitatea); null = pragul nu e atins.</summary>
    private static decimal? ValueOf(DiscountRuleData rule, CalcLine line, IReadOnlyList<CalcLine> all, decimal documentListValue, Func<decimal, decimal> money)
    {
        if (rule.Tiers.Count == 0)
        {
            return rule.Value ?? (rule.IsEditable ? rule.MaxValue : null);
        }

        var measure = rule.TierBasis switch
        {
            2 => all.Where(l => rule.LineKeys.Contains(l.LineKey)).Sum(l => l.BaseQty),
            3 => line.ListPrice is { } p ? money(p * line.Qty) : 0m,
            4 => documentListValue,
            _ => line.BaseQty,
        };
        return rule.Tiers.Where(t => t.Threshold <= measure).OrderByDescending(t => t.Threshold).Select(t => (decimal?)t.Value).FirstOrDefault();
    }

    private static decimal UnitDiscount(DiscountRuleData rule, decimal value, decimal price) => rule.Calc == DiscountCalc.Percent ? price * value / 100m : value;

    private static decimal DocumentAmount(DiscountRuleData rule, IReadOnlyList<Work> eligible, IReadOnlyList<CalcLine> all, decimal documentNet,
        Func<decimal, decimal> money)
    {
        var lines = eligible.Where(w => rule.LineKeys.Count == 0 || rule.LineKeys.Contains(w.Line.LineKey)).ToList();
        var basis = lines.Sum(w => w.CurrentNet);
        if (basis <= 0m)
        {
            return 0m;
        }

        decimal? value = rule.Value ?? (rule.IsEditable ? rule.MaxValue : null);
        if (rule.Tiers.Count > 0)
        {
            var measure = rule.TierBasis == 2 ? all.Where(l => rule.LineKeys.Count == 0 || rule.LineKeys.Contains(l.LineKey)).Sum(l => l.BaseQty) : documentNet;
            value = rule.Tiers.Where(t => t.Threshold <= measure).OrderByDescending(t => t.Threshold).Select(t => (decimal?)t.Value).FirstOrDefault();
        }

        return value is not { } v || v <= 0m ? 0m : rule.Calc == DiscountCalc.Percent ? money(basis * Math.Min(v, 100m) / 100m) : Math.Min(money(v), basis);
    }

    /// <summary>Repartizarea proportionala la precizia sumelor; diferenta de rotunjire merge pe linia cea mai mare (V2 3.7 pasul 6).</summary>
    private static void Allocate(IReadOnlyList<Work> lines, decimal amount, bool manual, Func<decimal, decimal> money)
    {
        var basis = lines.Sum(w => w.CurrentNet);
        var shares = lines.Select(w => money(amount * w.CurrentNet / basis)).ToList();
        var largest = lines.Select((w, i) => (w.CurrentNet, i)).OrderByDescending(x => x.CurrentNet).First().i;
        shares[largest] += amount - shares.Sum();
        for (var i = 0; i < lines.Count; i++)
        {
            lines[i].HeaderDiscount += shares[i];
            if (manual)
            {
                lines[i].HeaderManual += shares[i];
            }
        }
    }

    private static ErpException NotAllowed() => new(ErpErrorKind.Forbidden, "SALES_DISCOUNT_NOT_ALLOWED",
        "Regula de discount nu se poate adăuga: rolul, documentul, perioada sau articolul nu se potrivesc.");

    private sealed class Work(CalcLine line)
    {
        public CalcLine Line { get; } = line;

        public List<AppliedDiscountDto> Discounts { get; } = [];

        public decimal? UnitPrice { get; set; }

        public decimal Net { get; set; }

        public decimal ManualPct { get; set; }

        public bool Overridden { get; set; }

        public decimal HeaderDiscount { get; set; }

        public decimal HeaderManual { get; set; }

        public decimal BonusBaseQty { get; set; }

        public DiscountPresentation? Presentation { get; set; }

        public decimal CurrentNet => Net - HeaderDiscount;
    }
}
