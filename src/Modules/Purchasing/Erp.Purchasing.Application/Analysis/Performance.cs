using Erp.Core.Contracts;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Analysis;

// Performanta furnizorilor (02.04 A7 3.2, 4.1; pasul A7.2): instantaneul lunar construit noaptea pe seturi (numaratori si numitori), scorul si clasa calculate aici,
// scorul pe orice perioada din sume (nu din medii de procente), propunerile de termen de livrare real si vizibilitatea pe achizitor (BuyerDataScope).

/// <summary>Sumele unei luni (sau ale unei perioade, adunate) ale unui furnizor (purch.SupplierPerformanceMonth).</summary>
public sealed record PerformanceSums(int Deliveries, int OnTimeDeliveries, int InFullDeliveries, int OtifDeliveries, decimal ReceivedQtyBase, decimal IssueQtyBase,
    int DiscrepancyReports, int RejectedLots, int Recalls, decimal InvoicedNetRon, decimal PriceDeviationRon, int InvoicesWithOrder, int InvoicesMatched, int RfqSent,
    int RfqAnswered, decimal ConfirmDaysSum, int Confirmations, decimal LeadTimeDaysWeighted, decimal LeadTimeValueRon)
{
    public static PerformanceSums Zero { get; } = new(0, 0, 0, 0, 0m, 0m, 0, 0, 0, 0m, 0m, 0, 0, 0, 0, 0m, 0, 0m, 0m);

    public PerformanceSums Add(PerformanceSums o) => new(Deliveries + o.Deliveries, OnTimeDeliveries + o.OnTimeDeliveries, InFullDeliveries + o.InFullDeliveries,
        OtifDeliveries + o.OtifDeliveries, ReceivedQtyBase + o.ReceivedQtyBase, IssueQtyBase + o.IssueQtyBase, DiscrepancyReports + o.DiscrepancyReports,
        RejectedLots + o.RejectedLots, Recalls + o.Recalls, InvoicedNetRon + o.InvoicedNetRon, PriceDeviationRon + o.PriceDeviationRon, InvoicesWithOrder + o.InvoicesWithOrder,
        InvoicesMatched + o.InvoicesMatched, RfqSent + o.RfqSent, RfqAnswered + o.RfqAnswered, ConfirmDaysSum + o.ConfirmDaysSum, Confirmations + o.Confirmations,
        LeadTimeDaysWeighted + o.LeadTimeDaysWeighted, LeadTimeValueRon + o.LeadTimeValueRon);
}

/// <summary>Setarile scorului (A7 3.6).</summary>
public sealed record ScoreSettings(byte WeightDelivery, byte WeightQuality, byte WeightPrice, byte WeightInvoicing, byte WeightResponsiveness, decimal ClassAMin, decimal ClassBMin,
    short MinDeliveries, decimal LeadTimeProposalDays = 1m)
{
    public static ScoreSettings Default { get; } = new(40, 30, 15, 10, 5, 85m, 70m, 5);
}

/// <summary>Notele, scorul si clasa (A7 3.2), fara acces la date: testabil unitar.</summary>
public static class SupplierScoreRules
{
    private static decimal? Pct(decimal part, decimal whole) => whole <= 0m ? null : part / whole * 100m;

    public static (decimal? Delivery, decimal? Quality, decimal? Price, decimal? Invoicing, decimal? Responsiveness) Notes(PerformanceSums s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var issue = Pct(s.IssueQtyBase, s.ReceivedQtyBase);
        var price = Pct(s.PriceDeviationRon, s.InvoicedNetRon);
        return (Pct(s.OtifDeliveries, s.Deliveries), issue is { } i ? Math.Max(0m, 100m - 10m * i) : null, price is { } p ? Math.Max(0m, 100m - 10m * p) : null,
            Pct(s.InvoicesMatched, s.InvoicesWithOrder), Pct(s.RfqAnswered, s.RfqSent));
    }

    /// <summary>Scorul 0–100 (o zecimala) si clasa; sub numarul minim de livrari: „date insuficiente”. Ponderea unei note fara date se imparte pe celelalte.</summary>
    public static (decimal? Score, SupplierClass Class) Score(PerformanceSums s, ScoreSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (s.Deliveries < settings.MinDeliveries)
        {
            return (null, SupplierClass.InsufficientData);
        }

        var (d, q, p, inv, r) = Notes(s);
        var parts = new (decimal? Note, decimal Weight)[]
        {
            (d, settings.WeightDelivery), (q, settings.WeightQuality), (p, settings.WeightPrice), (inv, settings.WeightInvoicing), (r, settings.WeightResponsiveness),
        };
        var weight = parts.Where(x => x.Note is not null).Sum(x => x.Weight);
        if (weight <= 0m)
        {
            return (null, SupplierClass.InsufficientData);
        }

        var score = Math.Round(parts.Where(x => x.Note is not null).Sum(x => x.Note!.Value * x.Weight) / weight, 1, MidpointRounding.AwayFromZero);
        return (score, score >= settings.ClassAMin ? SupplierClass.A : score >= settings.ClassBMin ? SupplierClass.B : SupplierClass.C);
    }

    public static SupplierScoreDto Dto(int partnerId, DateOnly from, DateOnly to, PerformanceSums s, ScoreSettings settings)
    {
        var (score, cls) = Score(s, settings);
        static decimal? Round(decimal? v) => v is { } x ? Math.Round(x, 1, MidpointRounding.AwayFromZero) : null;
        return new SupplierScoreDto(partnerId, from, to, s.Deliveries, Round(Pct(s.OnTimeDeliveries, s.Deliveries)), Round(Pct(s.InFullDeliveries, s.Deliveries)),
            Round(Pct(s.OtifDeliveries, s.Deliveries)), s.ReceivedQtyBase <= 0m ? null : Math.Round(s.IssueQtyBase / s.ReceivedQtyBase * 100m, 2, MidpointRounding.AwayFromZero),
            s.InvoicedNetRon <= 0m ? null : Math.Round(s.PriceDeviationRon / s.InvoicedNetRon * 100m, 2, MidpointRounding.AwayFromZero), Round(Pct(s.InvoicesMatched, s.InvoicesWithOrder)),
            Round(Pct(s.RfqAnswered, s.RfqSent)), s.LeadTimeValueRon <= 0m ? null : Math.Round(s.LeadTimeDaysWeighted / s.LeadTimeValueRon, 1, MidpointRounding.AwayFromZero),
            score, cls);
    }

    /// <summary>Perioada implicita a scorului afisat: ultimele 12 luni (luna curenta inclusa).</summary>
    public static (DateOnly From, DateOnly To) Last12Months(DateOnly today) => (new DateOnly(today.Year, today.Month, 1).AddMonths(-11), today);
}

public sealed record PerformanceMonthRow(int PartnerId, string PartnerName, DateOnly Month, PerformanceSums Sums, decimal? Score, SupplierClass Class, bool IsFrozen);

/// <summary>OpenProposal = propunerea deschisa pe furnizor (SupplierTerms); VariantProposals = cele deschise pe variante (catalogul furnizorului).</summary>
public sealed record SupplierPerformanceDto(int PartnerId, string PartnerName, SupplierScoreDto Total, IReadOnlyList<PerformanceMonthRow> Months,
    LeadTimeProposalDto? OpenProposal, IReadOnlyList<LeadTimeProposalDto> VariantProposals);

public sealed record SupplierRankingRow(int PartnerId, string PartnerName, decimal InvoicedNetRon, SupplierScoreDto Score, decimal? PreviousScore);

public sealed record LeadTimeProposalDto(long Id, int PartnerId, string PartnerName, int? ItemVariantId, short DeclaredDays, decimal ActualDays, short ProposedDays, byte Status,
    DateTime CreatedAt, string? VariantLabel);

public sealed record BuildPerformanceResult(IReadOnlyList<DateOnly> Months, int Suppliers, int Proposals);

public sealed record BuyerScope(byte Scope, bool IsBuyer);

public interface ISupplierPerformanceStore
{
    Task<IReadOnlyList<int>> BuildAsync(int companyId, DateOnly month, DateOnly today, bool force, CancellationToken ct);

    Task<IReadOnlyList<PerformanceMonthRow>> GetMonthsAsync(int companyId, DateOnly from, DateOnly to, IReadOnlyList<int>? partnerIds, int? buyerId, CancellationToken ct);

    Task SetScoresAsync(int companyId, DateOnly month, IReadOnlyList<(int PartnerId, decimal? Score, SupplierClass Class)> scores, CancellationToken ct);

    Task FreezeAsync(int companyId, DateOnly month, CancellationToken ct);

    Task<IReadOnlyList<(long Id, int PartnerId, int? ItemVariantId, short DeclaredDays, decimal ActualDays)>> RefreshProposalsAsync(int companyId, DateOnly since, decimal threshold, CancellationToken ct);

    Task<IReadOnlyList<LeadTimeProposalDto>> ListProposalsAsync(int companyId, byte? status, CancellationToken ct);

    Task<int> DecideProposalAsync(int companyId, long id, bool accept, int userId, CancellationToken ct);

    Task<BuyerScope> GetBuyerScopeAsync(int companyId, int userId, CancellationToken ct);

    Task<ScoreSettings> GetScoreSettingsAsync(int companyId, CancellationToken ct);
}

/// <summary>
/// Vizibilitatea pe achizitor (A7 3.1): cu BuyerDataScope = 1, un utilizator cu furnizori atribuiti (achizitor) vede doar furnizorii lui; seful de achizitii (dreptul de
/// aprobare a evaluarilor), contabilii si auditorul (fara atribuiri) vad tot. Cererea directa pe un furnizor din afara vizibilitatii: 53810.
/// </summary>
public sealed class BuyerVisibility(ISupplierPerformanceStore store, ICurrentContext context)
{
    public async Task<int?> RestrictToAsync(CancellationToken ct)
    {
        if (context.HasPermission(PurchasingPermissions.EvaluationApprove))
        {
            return null;
        }

        var scope = await store.GetBuyerScopeAsync(context.CompanyId, context.UserId, ct).ConfigureAwait(false);
        return scope.Scope == 1 && scope.IsBuyer ? context.UserId : null;
    }

    public static ErpException Denied() =>
        new(ErpErrorKind.Forbidden, "PURCH_REPORT_SCOPE_DENIED", "Furnizorul nu e în vizibilitatea dumneavoastră (BuyerDataScope).");
}

/// <summary>Jobul de noapte (A7 4.1): luna curenta si cea anterioara (cat nu e inghetata). Month dat explicit = recalculare ceruta (53801 pe luna inghetata).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.PerformanceView)]
public sealed record BuildSupplierPerformance(DateOnly? Month = null) : ICommand<BuildPerformanceResult>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.PerformanceView)]
public sealed record GetSupplierPerformance(int PartnerId, DateOnly? From = null, DateOnly? To = null) : IQuery<SupplierPerformanceDto>;

/// <summary>Clasamentul furnizorilor pe perioada (implicit ultimele 12 luni), cu tendinta fata de scorul de pana la luna anterioara.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.PerformanceView)]
public sealed record ListSupplierPerformance(DateOnly? From = null, DateOnly? To = null) : IQuery<IReadOnlyList<SupplierRankingRow>>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.PerformanceView)]
public sealed record ListLeadTimeProposals(byte? Status = 1) : IQuery<IReadOnlyList<LeadTimeProposalDto>>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.LeadTimeAccept)]
[Audited("Purch.LeadTimeProposal.Decide")]
public sealed record DecideLeadTimeProposal(long Id, bool Accept) : ICommand<int>;

/// <summary>Scorul furnizorilor pentru celelalte parti (A2 compararea ofertelor, A3) si pentru Raportare.</summary>
public sealed class SupplierPerformanceReader(ISupplierPerformanceStore store, TimeProvider time) : ISupplierPerformanceReader
{
    public async Task<SupplierScoreDto?> GetScoreAsync(int companyId, int partnerId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var settings = await store.GetScoreSettingsAsync(companyId, ct).ConfigureAwait(false);
        var months = await store.GetMonthsAsync(companyId, from, to, [partnerId], null, ct).ConfigureAwait(false);
        return months.Count == 0 ? null
            : SupplierScoreRules.Dto(partnerId, from, to, months.Aggregate(PerformanceSums.Zero, (a, m) => a.Add(m.Sums)), settings);
    }

    public async Task<IReadOnlyList<SupplierScoreDto>> GetScoresAsync(int companyId, IReadOnlyList<int> partnerIds, CancellationToken ct)
    {
        var (from, to) = SupplierScoreRules.Last12Months(OrderDays.Today(time));
        var settings = await store.GetScoreSettingsAsync(companyId, ct).ConfigureAwait(false);
        var months = await store.GetMonthsAsync(companyId, from, to, partnerIds, null, ct).ConfigureAwait(false);
        return [.. months.GroupBy(m => m.PartnerId).Select(g => SupplierScoreRules.Dto(g.Key, from, to, g.Aggregate(PerformanceSums.Zero, (a, m) => a.Add(m.Sums)), settings))];
    }
}

internal sealed class BuildSupplierPerformanceHandler(ISupplierPerformanceStore store, IOutbox outbox, ICurrentContext context, TimeProvider time) : ICommandHandler<BuildSupplierPerformance, BuildPerformanceResult>
{
    public async Task<BuildPerformanceResult> Handle(BuildSupplierPerformance request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = OrderDays.Today(time);
        var current = new DateOnly(today.Year, today.Month, 1);
        DateOnly[] months = request.Month is { } m ? [new DateOnly(m.Year, m.Month, 1)] : [current.AddMonths(-1), current];
        var scoreSettings = await store.GetScoreSettingsAsync(companyId, cancellationToken).ConfigureAwait(false);
        var suppliers = new HashSet<int>();
        foreach (var month in months)
        {
            var partners = await store.BuildAsync(companyId, month, today, request.Month is not null, cancellationToken).ConfigureAwait(false);
            if (partners.Count == 0)
            {
                continue;
            }

            var rows = await store.GetMonthsAsync(companyId, month, month.AddMonths(1).AddDays(-1), partners, null, cancellationToken).ConfigureAwait(false);
            var scores = rows.Select(r => (r.PartnerId, Result: SupplierScoreRules.Score(r.Sums, scoreSettings))).ToList();
            await store.SetScoresAsync(companyId, month, [.. scores.Select(s => (s.PartnerId, s.Result.Score, s.Result.Class))], cancellationToken).ConfigureAwait(false);
            suppliers.UnionWith(partners);
            await outbox.EnqueueAsync(new PerformantaFurnizorCalculata(month, [.. scores.Select(s => new PerformantaFurnizorScor(s.PartnerId, s.Result.Score, (byte)s.Result.Class))])
                { CompanyId = companyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        }

        // Termenul real pe ultimele 6 luni fata de cel declarat (A7 3.2): propunere, nu schimbare automata.
        var proposals = await store.RefreshProposalsAsync(companyId, current.AddMonths(-5), scoreSettings.LeadTimeProposalDays, cancellationToken).ConfigureAwait(false);
        foreach (var p in proposals)
        {
            await outbox.EnqueueAsync(new PropunereTermenLivrare(p.Id, p.PartnerId, p.ItemVariantId, p.DeclaredDays, p.ActualDays) { CompanyId = companyId, CorrelationId = context.CorrelationId },
                cancellationToken).ConfigureAwait(false);
        }

        return new BuildPerformanceResult(months, suppliers.Count, proposals.Count);
    }
}

internal sealed class GetSupplierPerformanceHandler(ISupplierPerformanceStore store, BuyerVisibility visibility, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetSupplierPerformance, SupplierPerformanceDto>
{
    public async Task<SupplierPerformanceDto> Handle(GetSupplierPerformance request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var (defFrom, defTo) = SupplierScoreRules.Last12Months(OrderDays.Today(time));
        var (from, to) = (request.From ?? defFrom, request.To ?? defTo);
        var buyer = await visibility.RestrictToAsync(cancellationToken).ConfigureAwait(false);
        var months = await store.GetMonthsAsync(companyId, from, to, [request.PartnerId], buyer, cancellationToken).ConfigureAwait(false);
        if (buyer is not null && months.Count == 0)
        {
            var any = await store.GetMonthsAsync(companyId, from, to, [request.PartnerId], null, cancellationToken).ConfigureAwait(false);
            if (any.Count > 0)
            {
                throw BuyerVisibility.Denied();
            }
        }

        var settings = await store.GetScoreSettingsAsync(companyId, cancellationToken).ConfigureAwait(false);
        var total = SupplierScoreRules.Dto(request.PartnerId, from, to, months.Aggregate(PerformanceSums.Zero, (a, m) => a.Add(m.Sums)), settings);
        var open = (await store.ListProposalsAsync(companyId, 1, cancellationToken).ConfigureAwait(false)).Where(p => p.PartnerId == request.PartnerId).ToList();
        return new SupplierPerformanceDto(request.PartnerId, months.FirstOrDefault()?.PartnerName ?? string.Empty, total, months,
            open.FirstOrDefault(p => p.ItemVariantId is null), [.. open.Where(p => p.ItemVariantId is not null)]);
    }
}

internal sealed class ListSupplierPerformanceHandler(ISupplierPerformanceStore store, BuyerVisibility visibility, ICurrentContext context, TimeProvider time)
    : IQueryHandler<ListSupplierPerformance, IReadOnlyList<SupplierRankingRow>>
{
    public async Task<IReadOnlyList<SupplierRankingRow>> Handle(ListSupplierPerformance request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var (defFrom, defTo) = SupplierScoreRules.Last12Months(OrderDays.Today(time));
        var (from, to) = (request.From ?? defFrom, request.To ?? defTo);
        var buyer = await visibility.RestrictToAsync(cancellationToken).ConfigureAwait(false);
        var settings = await store.GetScoreSettingsAsync(companyId, cancellationToken).ConfigureAwait(false);
        var months = await store.GetMonthsAsync(companyId, from, to, null, buyer, cancellationToken).ConfigureAwait(false);
        var lastMonth = new DateOnly(to.Year, to.Month, 1);
        return [.. months.GroupBy(m => (m.PartnerId, m.PartnerName)).Select(g =>
            {
                var all = g.Aggregate(PerformanceSums.Zero, (a, m) => a.Add(m.Sums));
                var previous = g.Where(m => m.Month < lastMonth).Aggregate(PerformanceSums.Zero, (a, m) => a.Add(m.Sums));
                return new SupplierRankingRow(g.Key.PartnerId, g.Key.PartnerName, all.InvoicedNetRon, SupplierScoreRules.Dto(g.Key.PartnerId, from, to, all, settings),
                    SupplierScoreRules.Score(previous, settings).Score);
            })
            .OrderByDescending(r => r.InvoicedNetRon)];
    }
}

internal sealed class ListLeadTimeProposalsHandler(ISupplierPerformanceStore store, ICurrentContext context) : IQueryHandler<ListLeadTimeProposals, IReadOnlyList<LeadTimeProposalDto>>
{
    public Task<IReadOnlyList<LeadTimeProposalDto>> Handle(ListLeadTimeProposals request, CancellationToken cancellationToken) =>
        store.ListProposalsAsync(context.CompanyId, request.Status, cancellationToken);
}

internal sealed class DecideLeadTimeProposalHandler(ISupplierPerformanceStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<DecideLeadTimeProposal, int>
{
    public async Task<int> Handle(DecideLeadTimeProposal request, CancellationToken cancellationToken)
    {
        var partner = await store.DecideProposalAsync(context.CompanyId, request.Id, request.Accept, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.LeadTimeProposal", request.Id, new { request.Accept, PartnerId = partner });
        return partner;
    }
}
