using Erp.Core.Contracts;
using Erp.Purchasing.Application.Needs;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Quotations;

// Compararea ofertelor, atribuirea si comenzile din oferte (02.04 A2 3.5.1, 4.5, 4.6; pasul A2.3). Pretul comparabil se calculeaza in C# (SP-13): pretul net
// × cursul BNR al zilei × (1 + transportul ofertei repartizat pe valoarea liniilor atribuite din ea) ÷ factorul UM-ului spre baza.

public sealed record ComparisonRfqLine(long Id, short LineNumber, int? ItemVariantId, string Label, decimal Qty, decimal UomFactor, long? NeedLineId, long? NeedId,
    int? NeedWarehouseId, int? IncumbentPartnerId);

public sealed record ComparisonQuotation(long Id, string? Number, string? SupplierReference, int PartnerId, string PartnerName, string CurrencyCode, decimal FreightAmount,
    decimal? MinOrderAmount, short? LeadTimeDays, short? PaymentTermDays, string? Incoterm, string? IncotermPlace, DateOnly ValidUntil, byte Status, byte? Rating,
    decimal? PerformanceScore = null);

public sealed record ComparisonQuoteLine(long Id, long QuotationId, long RfqLineId, int? ItemVariantId, string? Description, int UomId, decimal UomFactor, decimal Qty,
    decimal MinQty, decimal UnitPrice, decimal DiscountPct, short? LeadTimeDays, bool IsAlternative);

public sealed record SavedAward(long RfqLineId, long QuotationLineId, decimal AwardedQty, string? Reason);

/// <summary>Datele cererii pentru comparare (purch.usp_QuotationComparison_Get): liniile, ofertele active, liniile lor si atribuirea salvata.</summary>
public sealed record ComparisonData(long RfqId, string? Number, byte Status, decimal EstimatedValueRon, int? DeliveryWarehouseId, DateOnly? DeliveryDate,
    IReadOnlyList<ComparisonRfqLine> Lines, IReadOnlyList<ComparisonQuotation> Quotations, IReadOnlyList<ComparisonQuoteLine> QuoteLines, IReadOnlyList<SavedAward> Awards);

/// <summary>O alegere pe linie de cerere; Qty in UM-ul liniei de cerere (impartirea intre furnizori = mai multe randuri pe aceeasi linie).</summary>
public sealed record AwardInput(long RfqLineId, long QuotationLineId, decimal Qty, string? Reason = null);

public sealed record ComparisonCandidate(long QuotationLineId, long QuotationId, string? QuotationNumber, int PartnerId, string PartnerName, string CurrencyCode,
    decimal UnitPrice, decimal DiscountPct, decimal MinQty, bool IsAlternative, string? Description, bool IsExpired, decimal ComparablePriceRon, decimal? Score,
    bool IsBest, decimal AwardedQty, string? AwardReason);

public sealed record ComparisonLine(long RfqLineId, short LineNumber, string Label, decimal Qty, int QuotesReceived, long? BestQuotationLineId, decimal? BestComparablePriceRon,
    IReadOnlyList<ComparisonCandidate> Candidates);

public sealed record ComparisonSupplier(long QuotationId, string? Number, int PartnerId, string PartnerName, string CurrencyCode, decimal Rate, short? LeadTimeDays,
    short? PaymentTermDays, decimal RatingScore, decimal FreightAmount, decimal? MinOrderAmount, bool IsExpired);

public sealed record QuotationComparison(long RfqId, string? Number, byte Basis, IReadOnlyList<ComparisonLine> Lines, IReadOnlyList<ComparisonSupplier> Suppliers,
    decimal AwardedValueRon, decimal? IncumbentValueRon);

/// <summary>Un rand de atribuire de salvat (3.5.1), cu instantaneul compararii.</summary>
public sealed record AwardSave(long RfqLineId, long QuotationLineId, decimal AwardedQty, decimal ComparablePriceRon, decimal BestComparablePriceRon, long BestQuotationLineId,
    byte QuotesReceived, bool IsBest, string? Reason);

public sealed record AwardGenerated(long RfqId, IReadOnlyList<long> OrderIds);

public interface IQuotationAwardStore
{
    Task<ComparisonData?> GetComparisonDataAsync(int companyId, long rfqId, CancellationToken ct);

    Task<bool> HasOrdersAsync(int companyId, long rfqId, CancellationToken ct);

    Task SaveAwardAsync(int companyId, long rfqId, IReadOnlyList<AwardSave> awards, decimal awardedValueRon, decimal? incumbentValueRon, int userId, CancellationToken ct);

    Task RefreshStatusAsync(long rfqId, CancellationToken ct);
}

/// <summary>Setarile compararii (A2 3.6): baza (1 pret comparabil, 2 scor) si ponderile scorului.</summary>
public sealed record ComparisonSettings(byte Basis, byte WeightPrice, byte WeightLeadTime, byte WeightPaymentTerm, byte WeightRating);

/// <summary>Calculul compararii (4.5), fara acces la date: testabil unitar.</summary>
public static class QuoteComparisonRules
{
    /// <summary>Nota de rating: scorul A7 pe 12 luni; cu „date insuficiente”, cel manual (1–5) ÷ 5 × 100; fara niciunul, 60 (precizarea din A7, 27.11.2026).</summary>
    public static decimal RatingScore(byte? manual, decimal? performance = null) => performance ?? (manual is { } r and > 0 ? r / 5m * 100m : 60m);

    public static QuotationComparison Compute(ComparisonData data, IReadOnlyList<AwardInput> selection, DateOnly today, IReadOnlyDictionary<string, decimal> rates,
        ComparisonSettings settings, Func<decimal, decimal> roundPrice, Func<decimal, decimal> roundAmount)
    {
        var quotations = data.Quotations.ToDictionary(q => q.Id);
        var lines = data.Lines.ToDictionary(l => l.Id);
        var quoteLines = data.QuoteLines.Where(ql => quotations.ContainsKey(ql.QuotationId) && lines.ContainsKey(ql.RfqLineId)).ToList();
        var awarded = selection.GroupBy(a => a.QuotationLineId).ToDictionary(g => g.Key, g => g.Sum(a => a.Qty));
        var reasons = selection.Where(a => !string.IsNullOrWhiteSpace(a.Reason)).GroupBy(a => a.QuotationLineId).ToDictionary(g => g.Key, g => g.First().Reason!.Trim());
        decimal Rate(string currency) => currency == "RON" ? 1m : rates[currency];
        static decimal Net(ComparisonQuoteLine ql) => ql.UnitPrice * (1 - ql.DiscountPct / 100m);
        decimal InQuoteUom(ComparisonQuoteLine ql, decimal rfqQty) => rfqQty * lines[ql.RfqLineId].UomFactor / ql.UomFactor;

        // Pragul aplicabil cantitatii cerute (3.5), pe oferta si linie; alternativele raman fiecare candidat separat.
        var candidates = new List<ComparisonQuoteLine>();
        foreach (var group in quoteLines.GroupBy(ql => (ql.RfqLineId, ql.QuotationId, ql.IsAlternative, Alt: ql.IsAlternative ? ql.Id : 0)))
        {
            var requested = lines[group.Key.RfqLineId].Qty;
            var fitting = group.Where(ql => ql.MinQty <= InQuoteUom(ql, requested)).OrderByDescending(ql => ql.MinQty).FirstOrDefault();
            candidates.Add(fitting ?? group.OrderBy(ql => ql.MinQty).First());
        }

        // Transportul se repartizeaza pe valoarea liniilor atribuite din oferta; fara linii atribuite, pe valoarea tuturor liniilor ei ofertate.
        var ratios = new Dictionary<long, decimal>();
        foreach (var q in data.Quotations)
        {
            var selected = quoteLines.Where(ql => ql.QuotationId == q.Id && awarded.ContainsKey(ql.Id)).Sum(ql => InQuoteUom(ql, awarded[ql.Id]) * Net(ql));
            var basis = selected > 0m ? selected
                : candidates.Where(ql => ql.QuotationId == q.Id).Sum(ql => InQuoteUom(ql, lines[ql.RfqLineId].Qty) * Net(ql));
            ratios[q.Id] = basis > 0m ? q.FreightAmount / basis : 0m;
        }

        decimal Comparable(ComparisonQuoteLine ql) => roundPrice(Net(ql) * Rate(quotations[ql.QuotationId].CurrencyCode) * (1 + ratios[ql.QuotationId]) / ql.UomFactor);
        bool Expired(ComparisonQuoteLine ql) => quotations[ql.QuotationId].ValidUntil < today;

        var result = new List<ComparisonLine>();
        foreach (var line in data.Lines.OrderBy(l => l.LineNumber))
        {
            var own = candidates.Where(c => c.RfqLineId == line.Id).ToList();
            var extra = quoteLines.Where(ql => ql.RfqLineId == line.Id && awarded.ContainsKey(ql.Id) && !own.Contains(ql)).ToList();
            var all = own.Concat(extra).ToList();
            var eligible = own.Where(c => !Expired(c)).ToList();
            var scores = Scores(eligible, quotations, settings, Comparable);
            ComparisonQuoteLine? best = settings.Basis == 2 && scores.Count > 0
                ? eligible.OrderByDescending(c => scores[c.Id]).ThenBy(Comparable).First()
                : eligible.OrderBy(Comparable).FirstOrDefault();
            var bestValue = best is null ? (decimal?)null : Comparable(best);
            result.Add(new ComparisonLine(line.Id, line.LineNumber, line.Label, line.Qty, own.Select(c => c.QuotationId).Distinct().Count(), best?.Id, bestValue,
                [.. all.Select(c =>
                {
                    var q = quotations[c.QuotationId];
                    var value = Comparable(c);
                    var isBest = best is not null && (c.Id == best.Id || (settings.Basis == 2 ? scores.GetValueOrDefault(c.Id) >= scores[best.Id] && !Expired(c) : value <= bestValue && !Expired(c)));
                    return new ComparisonCandidate(c.Id, c.QuotationId, q.Number, q.PartnerId, q.PartnerName, q.CurrencyCode, c.UnitPrice, c.DiscountPct, c.MinQty, c.IsAlternative,
                        c.Description, Expired(c), value, scores.TryGetValue(c.Id, out var s) ? s : null, isBest, awarded.GetValueOrDefault(c.Id),
                        reasons.GetValueOrDefault(c.Id));
                })]));
        }

        var awardedQuotes = quoteLines.Where(ql => awarded.ContainsKey(ql.Id)).Select(ql => ql.QuotationId).ToHashSet();
        var total = quoteLines.Where(ql => awarded.ContainsKey(ql.Id)).Sum(ql => InQuoteUom(ql, awarded[ql.Id]) * Net(ql) * Rate(quotations[ql.QuotationId].CurrencyCode))
            + data.Quotations.Where(q => awardedQuotes.Contains(q.Id)).Sum(q => q.FreightAmount * Rate(q.CurrencyCode));

        // Oferta furnizorului actual (furnizorul preferat al variantelor) pentru aceleasi cantitati, cand a ofertat toate liniile atribuite.
        decimal? incumbent = null;
        var awardedLines = selection.GroupBy(a => a.RfqLineId).ToDictionary(g => g.Key, g => g.Sum(a => a.Qty));
        var partners = data.Lines.Where(l => awardedLines.ContainsKey(l.Id)).Select(l => l.IncumbentPartnerId).Distinct().ToList();
        if (awardedLines.Count > 0 && partners is [int partner])
        {
            var quote = data.Quotations.FirstOrDefault(q => q.PartnerId == partner);
            var picks = quote is null ? [] : awardedLines.Select(a => candidates.FirstOrDefault(c => c.QuotationId == quote.Id && c.RfqLineId == a.Key && !c.IsAlternative)).ToList();
            if (quote is not null && picks.All(p => p is not null))
            {
                incumbent = roundAmount(picks.Sum(p => InQuoteUom(p!, awardedLines[p!.RfqLineId]) * Net(p!)) * Rate(quote.CurrencyCode) + quote.FreightAmount * Rate(quote.CurrencyCode));
            }
        }

        return new QuotationComparison(data.RfqId, data.Number, settings.Basis, result,
            [.. data.Quotations.Select(q => new ComparisonSupplier(q.Id, q.Number, q.PartnerId, q.PartnerName, q.CurrencyCode, Rate(q.CurrencyCode), q.LeadTimeDays,
                q.PaymentTermDays, RatingScore(q.Rating, q.PerformanceScore), q.FreightAmount, q.MinOrderAmount, q.ValidUntil < today))],
            roundAmount(total), incumbent);
    }

    private static Dictionary<long, decimal> Scores(List<ComparisonQuoteLine> eligible, Dictionary<long, ComparisonQuotation> quotations, ComparisonSettings settings,
        Func<ComparisonQuoteLine, decimal> comparable)
    {
        if (settings.Basis != 2 || eligible.Count == 0)
        {
            return [];
        }

        decimal Lead(ComparisonQuoteLine c) => c.LeadTimeDays ?? quotations[c.QuotationId].LeadTimeDays ?? 0;
        decimal Pay(ComparisonQuoteLine c) => quotations[c.QuotationId].PaymentTermDays ?? 0;
        var minPrice = eligible.Min(comparable);
        var minLead = eligible.Min(Lead);
        var maxPay = eligible.Max(Pay);
        return eligible.ToDictionary(c => c.Id, c =>
        {
            var price = comparable(c) <= 0m ? 100m : minPrice / comparable(c) * 100m;
            var lead = Lead(c) <= 0m ? 100m : minLead / Lead(c) * 100m;
            var pay = maxPay <= 0m ? 100m : Pay(c) / maxPay * 100m;
            var rating = RatingScore(quotations[c.QuotationId].Rating, quotations[c.QuotationId].PerformanceScore);
            return Indicator.Round((settings.WeightPrice * price + settings.WeightLeadTime * lead + settings.WeightPaymentTerm * pay + settings.WeightRating * rating) / 100m, 2);
        });
    }
}

/// <summary>Compararea cu atribuirea data (null = cea salvata), fara a salva; pretul comparabil se recalculeaza la fiecare bifare (4.5).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.RfqManage)]
public sealed record GetQuotationComparison(long RfqId, IReadOnlyList<AwardInput>? Selection = null) : IQuery<QuotationComparison>;

/// <summary>Salvarea atribuirii (4.5 pasul 3): instantaneul RfqAward, liniile si ofertele acceptate sau respinse, cererea atribuita, OfertaAtribuita.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.QuotationAward)]
[Audited("Purch.Rfq.Award")]
/// <remarks>Cu <c>ThankRejectedSuppliers</c>, la prima atribuire furnizorii ale caror oferte nu au fost alese primesc emailul de multumire (optional).</remarks>
public sealed record SaveRfqAward(long RfqId, IReadOnlyList<AwardInput> Awards, bool ThankRejectedSuppliers = false) : ICommand<QuotationComparison>;

/// <summary>CF-OF (4.5 pasul 4, 4.6): cate o comanda in ciorna pe oferta acceptata, cu ORDER pe linia de oferta si, indirect, pe linia de necesar.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.QuotationAward)]
[Audited("Purch.Rfq.Orders")]
public sealed record GenerateOrdersFromAward(long RfqId) : ICommand<AwardGenerated>;

/// <summary>Compararea pe datele salvate, cu cursurile zilei si precizia firmei.</summary>
public sealed class QuotationComparer(IQuotationAwardStore store, IExchangeRateProvider rates, IPurchaseSettingsProvider settings, IPrecisionService precision,
    ISupplierPerformanceReader performance, ICurrentContext context, TimeProvider time)
{
    public async Task<(ComparisonData Data, QuotationComparison Result, PurchaseSettingsDto Config)> CompareAsync(long rfqId, IReadOnlyList<AwardInput>? selection,
        CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var today = OrderDays.Today(time);
        var data = await store.GetComparisonDataAsync(companyId, rfqId, ct).ConfigureAwait(false) ?? throw RfqErrors.NotFound();
        var config = await settings.GetAsync(companyId, ct).ConfigureAwait(false);
        var info = await precision.ResolveAsync(companyId, null, null, ct).ConfigureAwait(false);
        var currencies = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var currency in data.Quotations.Select(q => q.CurrencyCode).Where(c => c != "RON").Distinct())
        {
            currencies[currency] = (await rates.GetRateAsync(currency, today, ct).ConfigureAwait(false)).PerUnit;
        }

        var scores = data.Quotations.Count == 0 ? []
            : (await performance.GetScoresAsync(companyId, [.. data.Quotations.Select(q => q.PartnerId).Distinct()], ct).ConfigureAwait(false)).ToDictionary(x => x.PartnerId, x => x.Score);
        data = data with { Quotations = [.. data.Quotations.Select(q => q with { PerformanceScore = scores.GetValueOrDefault(q.PartnerId) })] };
        var chosen = selection ?? [.. data.Awards.Select(a => new AwardInput(a.RfqLineId, a.QuotationLineId, a.AwardedQty, a.Reason))];
        var result = QuoteComparisonRules.Compute(data, chosen, today, currencies, new ComparisonSettings(config.QuoteComparisonBasis, config.QuoteWeightPrice,
            config.QuoteWeightLeadTime, config.QuoteWeightPaymentTerm, config.QuoteWeightRating), v => precision.RoundPrice(v, info), v => precision.RoundAmount(v, info));
        return (data, result, config);
    }
}

internal sealed class GetQuotationComparisonHandler(QuotationComparer comparer) : IQueryHandler<GetQuotationComparison, QuotationComparison>
{
    public async Task<QuotationComparison> Handle(GetQuotationComparison request, CancellationToken cancellationToken) =>
        (await comparer.CompareAsync(request.RfqId, request.Selection, cancellationToken).ConfigureAwait(false)).Result;
}

internal sealed class SaveRfqAwardHandler(QuotationComparer comparer, IQuotationAwardStore store, IOutbox outbox, RfqSupplierMails mails, ITransactionTypeService transactions,
    ICurrentContext context, TimeProvider time, IAuditScope audit) : ICommandHandler<SaveRfqAward, QuotationComparison>
{
    public async Task<QuotationComparison> Handle(SaveRfqAward request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = OrderDays.Today(time);
        if (await store.HasOrdersAsync(companyId, request.RfqId, cancellationToken).ConfigureAwait(false))
        {
            throw new ErpException(ErpErrorKind.Conflict, QuotationErrorCodes.AwardLocked, "Din atribuire s-a generat deja o comandă; închideți linia de ofertă și refaceți atribuirea.");
        }

        var awards = request.Awards.Where(a => a.Qty > 0m).ToList();
        var (data, result, config) = await comparer.CompareAsync(request.RfqId, awards, cancellationToken).ConfigureAwait(false);
        if (data.Status is not (RfqStatus.Sent or RfqStatus.Awarded) || awards.Count == 0)
        {
            throw new ErpException(ErpErrorKind.Conflict, "PURCH_INVALID_DATA", "Atribuirea se face pe o cerere trimisă, cu cel puțin o linie aleasă.");
        }

        var quoteLines = data.QuoteLines.ToDictionary(ql => ql.Id);
        var quotations = data.Quotations.ToDictionary(q => q.Id);
        foreach (var award in awards)
        {
            if (!quoteLines.TryGetValue(award.QuotationLineId, out var ql) || ql.RfqLineId != award.RfqLineId)
            {
                throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_REFERENCE", "O linie atribuită nu aparține unei oferte active la linia de cerere.");
            }

            if (quotations[ql.QuotationId].ValidUntil < today)
            {
                throw new ErpException(ErpErrorKind.Conflict, QuotationErrorCodes.Expired,
                    $"Oferta {quotations[ql.QuotationId].Number} a expirat; acceptarea cere prelungirea confirmată de furnizor.");
            }
        }

        // Regula 8: cel mult cantitatea ceruta plus toleranta tranzactiei CF-OF a utilizatorului (fara tranzactie, 0).
        var tolerancePct = await QuotationRules.AwardTolerancePctAsync(transactions, companyId, cancellationToken).ConfigureAwait(false);
        foreach (var line in data.Lines)
        {
            if (awards.Where(a => a.RfqLineId == line.Id).Sum(a => a.Qty) > QuotationRules.AwardLimit(line.Qty, tolerancePct))
            {
                throw new ErpException(ErpErrorKind.Conflict, QuotationErrorCodes.QtyExceeded,
                    $"Cantitatea atribuită pe linia {line.LineNumber} depășește cererea plus toleranța de {tolerancePct.ToString("0.##", System.Globalization.CultureInfo.GetCultureInfo("ro-RO"))}%.");
            }
        }

        // Regula 9: motivul se cere cand nu se alege cea mai buna oferta sau, peste prag, cand sunt sub numarul minim de oferte.
        var saves = new List<AwardSave>();
        foreach (var award in awards)
        {
            var line = result.Lines.Single(l => l.RfqLineId == award.RfqLineId);
            var candidate = line.Candidates.Single(c => c.QuotationLineId == award.QuotationLineId);
            var fewQuotes = data.EstimatedValueRon > config.MinQuotesAboveRon && line.QuotesReceived < config.MinQuotesCount;
            if ((!candidate.IsBest || fewQuotes) && string.IsNullOrWhiteSpace(award.Reason))
            {
                throw new ErpException(ErpErrorKind.Validation, QuotationErrorCodes.ReasonRequired, fewQuotes
                    ? $"Linia {line.LineNumber}: sub {config.MinQuotesCount} oferte la o cerere peste prag; motivul este obligatoriu."
                    : $"Linia {line.LineNumber}: nu e aleasă cea mai bună ofertă; motivul este obligatoriu.");
            }

            saves.Add(new AwardSave(award.RfqLineId, award.QuotationLineId, award.Qty, candidate.ComparablePriceRon, line.BestComparablePriceRon ?? candidate.ComparablePriceRon,
                line.BestQuotationLineId ?? candidate.QuotationLineId, (byte)Math.Min(line.QuotesReceived, 255), candidate.IsBest, award.Reason?.Trim()));
        }

        await store.SaveAwardAsync(companyId, data.RfqId, saves, result.AwardedValueRon, result.IncumbentValueRon, context.UserId, cancellationToken).ConfigureAwait(false);
        var linesById = data.Lines.ToDictionary(l => l.Id);
        await outbox.EnqueueAsync(new OfertaAtribuita(data.RfqId, data.Number ?? string.Empty, result.AwardedValueRon,
            result.IncumbentValueRon is { } incumbent ? incumbent - result.AwardedValueRon : null,
            [.. saves.Select(s => new OfertaAtribuitaLine(s.RfqLineId, quotations[quoteLines[s.QuotationLineId].QuotationId].PartnerId,
                quoteLines[s.QuotationLineId].ItemVariantId ?? linesById[s.RfqLineId].ItemVariantId, s.AwardedQty, s.ComparablePriceRon, s.BestComparablePriceRon, s.IsBest))])
            { CompanyId = companyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        var thanked = 0;
        if (request.ThankRejectedSuppliers && data.Status == RfqStatus.Sent)
        {
            // Doar la prima atribuire (cererea inca „Trimisa”), ca o reatribuire sa nu multumeasca a doua oara.
            var awardedQuotes = saves.Select(s => quoteLines[s.QuotationLineId].QuotationId).ToHashSet();
            var rejected = data.Quotations.Where(q => !awardedQuotes.Contains(q.Id)).Select(q => q.PartnerId).ToHashSet();
            thanked = await mails.ThankRejectedAsync(data.RfqId, rejected, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Purch.Rfq", data.RfqId, new { Awards = saves.Count, result.AwardedValueRon, ThankedSuppliers = thanked });
        return result;
    }
}

internal sealed class GenerateOrdersFromAwardHandler(IQuotationAwardStore store, IPurchaseNeedStore needs, IPurchaseOrderStore orders, PurchaseOrderBuilder builder,
    IDocumentLinkService links, ITransactionTypeService transactions, IPurchaseSettingsProvider settings, ICurrentContext context, TimeProvider time, IAuditScope audit)
    : ICommandHandler<GenerateOrdersFromAward, AwardGenerated>
{
    public async Task<AwardGenerated> Handle(GenerateOrdersFromAward request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = OrderDays.Today(time);
        var data = await store.GetComparisonDataAsync(companyId, request.RfqId, cancellationToken).ConfigureAwait(false) ?? throw RfqErrors.NotFound();
        if (data.Status != RfqStatus.Awarded || data.Awards.Count == 0)
        {
            throw new ErpException(ErpErrorKind.Conflict, "PURCH_INVALID_DATA", "Comenzile se generează dintr-o cerere atribuită.");
        }

        var transaction = await RfqErrors.TransactionAsync(transactions, companyId, PurchaseDocumentTypes.PurchaseOrder, "CF-OF", cancellationToken).ConfigureAwait(false);
        var quoteLines = data.QuoteLines.ToDictionary(ql => ql.Id);
        var lines = data.Lines.ToDictionary(l => l.Id);
        if (data.Awards.Any(a => quoteLines[a.QuotationLineId].ItemVariantId is null))
        {
            throw new ErpException(ErpErrorKind.Conflict, QuotationErrorCodes.LineUncoded, "O linie de ofertă acceptată nu are variantă; codificați-o înainte de comandă.");
        }

        var quoteKeys = data.Awards.Select(a => a.QuotationLineId).Distinct().Select(id => new SourceLineKey(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.SupplierQuotation,
            quoteLines[id].QuotationId, id, PurchaseConsumptionGroups.Order)).ToList();
        var quoteAvailable = (await links.GetAvailableAsync(quoteKeys, cancellationToken).ConfigureAwait(false)).ToDictionary(a => a.Line.LineId!.Value, a => a.Available);
        var needKeys = data.Lines.Where(l => l.NeedLineId is not null).Select(l => new SourceLineKey(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.PurchaseNeed,
            l.NeedId!.Value, l.NeedLineId, PurchaseConsumptionGroups.Order)).ToList();
        var needAvailable = needKeys.Count == 0 ? [] : (await links.GetAvailableAsync(needKeys, cancellationToken).ConfigureAwait(false))
            .ToDictionary(a => a.Line.LineId!.Value, a => a.Available);

        var freightItem = (await settings.GetAsync(companyId, cancellationToken).ConfigureAwait(false)).FreightItemVariantId;
        var created = new List<long>();
        foreach (var group in data.Awards.Where(a => quoteAvailable.GetValueOrDefault(a.QuotationLineId) > 0m).GroupBy(a => quoteLines[a.QuotationLineId].QuotationId))
        {
            var quote = data.Quotations.Single(q => q.Id == group.Key);
            var awards = group.ToList();
            // Gestiunea comenzii e optionala: a cererii sau a primului referat, daca exista.
            var warehouse = data.DeliveryWarehouseId ?? awards.Select(a => lines[a.RfqLineId].NeedWarehouseId).FirstOrDefault(w => w is not null);
            var requested = data.DeliveryDate is { } d && d > today ? d : (DateOnly?)null;
            var orderLines = awards.Select(a =>
            {
                var ql = quoteLines[a.QuotationLineId];
                var qtyBase = Math.Min(a.AwardedQty * lines[a.RfqLineId].UomFactor, quoteAvailable[a.QuotationLineId]);
                return new OrderLineInput(ql.ItemVariantId!.Value, ql.UomId, qtyBase / ql.UomFactor, ql.UnitPrice, ql.DiscountPct, $"Oferta {quote.Number}", null, null, null, null);
            }).ToList();

            // Transportul ofertei: linie separata pe articolul de transport al firmei (A3 „Din oferta acceptata”), la final, fara legatura cu oferta;
            // fara articol in setari ramane notat in observatiile interne.
            var internalNote = $"Din oferta {quote.Number}, cererea {data.Number}";
            var lineInputs = orderLines;
            if (quote.FreightAmount > 0m)
            {
                if (freightItem is int freight)
                {
                    lineInputs = [.. orderLines, new OrderLineInput(freight, null, 1m, quote.FreightAmount, 0m, $"Transport din oferta {quote.Number}", null, null, null, null)];
                }
                else
                {
                    internalNote += $"; transportul ofertei ({quote.FreightAmount.ToString("N2", System.Globalization.CultureInfo.GetCultureInfo("ro-RO"))} {quote.CurrencyCode}) "
                        + "nu e pe comandă: alegeți articolul de transport în setările de achiziții";
                }
            }

            var save = new SavePurchaseOrder(null, quote.PartnerId, today, quote.CurrencyCode, warehouse, requested, null, quote.PaymentTermDays, null, quote.Incoterm,
                quote.IncotermPlace, null, null, null, quote.SupplierReference is null ? null : $"Oferta dumneavoastră {quote.SupplierReference}",
                internalNote, transaction.Id, lineInputs, null);
            var build = await builder.BuildAsync(save, keepLineNumbers: false, cancellationToken).ConfigureAwait(false);
            var (orderId, _) = await orders.SaveAsync(companyId, build.Order, context.UserId, cancellationToken).ConfigureAwait(false);
            var order = (await orders.GetAsync(companyId, orderId, cancellationToken).ConfigureAwait(false))!;

            // ORDER pe linia de oferta si, indirect, pe linia de necesar de la originea cererii, cel mult restul ei (4.6).
            var requests = new List<LinkRequest>();
            for (var i = 0; i < awards.Count; i++)
            {
                var a = awards[i];
                var qtyBase = orderLines[i].Qty * quoteLines[a.QuotationLineId].UomFactor;
                requests.Add(new LinkRequest(new SourceLineKey(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.SupplierQuotation, quote.Id, a.QuotationLineId,
                    PurchaseConsumptionGroups.Order), order.Lines[i].Id, qtyBase, null, null));
                var rfqLine = lines[a.RfqLineId];
                if (rfqLine.NeedLineId is { } needLine && needAvailable.GetValueOrDefault(needLine) > 0m)
                {
                    var take = Math.Min(qtyBase, needAvailable[needLine]);
                    needAvailable[needLine] -= take;
                    requests.Add(new LinkRequest(new SourceLineKey(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.PurchaseNeed, rfqLine.NeedId!.Value, needLine,
                        PurchaseConsumptionGroups.Order), order.Lines[i].Id, take, null, null));
                }
            }

            await links.ConsumeAsync(companyId, new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.PurchaseOrder, orderId), transaction.Id, requests,
                LinkState.Draft, cancellationToken).ConfigureAwait(false);
            created.Add(orderId);
        }

        foreach (var needId in data.Lines.Where(l => l.NeedId is not null).Select(l => l.NeedId!.Value).Distinct())
        {
            await needs.RefreshOpenAsync(needId, cancellationToken).ConfigureAwait(false);
        }

        await store.RefreshStatusAsync(data.RfqId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.Rfq", data.RfqId, new { Orders = created });
        return new AwardGenerated(data.RfqId, created);
    }
}

/// <summary>Regulile atribuirii care nu cer date: limita cantitatii cu toleranta tranzactiei CF-OF (A2 regula 8).</summary>
public static class QuotationRules
{
    public const string OrderFromQuotationCode = "CF-OF";

    /// <summary>Cantitatea ceruta plus toleranta, in aceeasi UM; toleranta negativa se trateaza ca 0.</summary>
    public static decimal AwardLimit(decimal requestedQty, decimal tolerancePct) => requestedQty * (1m + Math.Max(tolerancePct, 0m) / 100m);

    /// <summary>
    /// Toleranta efectiva a tranzactiei CF-OF a utilizatorului, ca in Nucleu (GenerateFromSources): procentul tranzactiei (A1 3.2: permisa, implicit 0;
    /// decizia 11), 0 cand comportamentul o interzice sau cand tranzactia lipseste.
    /// </summary>
    public static async Task<decimal> AwardTolerancePctAsync(ITransactionTypeService transactions, int companyId, CancellationToken ct)
    {
        var transaction = (await transactions.ListForUserAsync(companyId, PurchaseDocumentTypes.PurchaseOrder, ct).ConfigureAwait(false))
            .FirstOrDefault(t => t.Code == OrderFromQuotationCode);
        return transaction is null || Behaviors.PurchaseBehaviors.All.Any(b => b.Behavior == transaction.Behavior && b.ForbidsTolerance)
            ? 0m : transaction.OverTolerancePct;
    }
}
