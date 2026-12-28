using Erp.Core.Contracts;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Analysis;

// Evaluarea furnizorilor (02.04 A7 3.3, 4.2; pasul A7.3): campania, documentul EVF cu indicatorii copiati din performanta, criteriile manuale, scorul final, decizia
// propusa din clasa, planul de actiuni, aprobarea si efectul deciziei (blocarea furnizorului la „Neaprobat”).

public enum EvaluationDecision : byte
{
    Approved = 1,
    ConditionallyApproved = 2,
    NotApproved = 3,
}

public static class EvaluationStatus
{
    public const byte Draft = 1;
    public const byte Submitted = 2;
    public const byte Validated = 3;
    public const byte Cancelled = 9;
}

/// <summary>Scorurile evaluarii (A7 3.3), fara acces la date: testabil unitar.</summary>
public static class EvaluationRules
{
    /// <summary>Media criteriilor (1–5) adusa la 0–100: 1 → 0, 5 → 100 (3,8 → 70,0, exemplul EVF 0012).</summary>
    public static decimal? ManualScore(IEnumerable<byte?> ratings)
    {
        var rated = ratings.Where(r => r is > 0).Select(r => (decimal)r!.Value).ToList();
        return rated.Count == 0 ? null : Indicator.Round((rated.Average() - 1m) / 4m * 100m, 1);
    }

    /// <summary>Scorul final = calculat × AutoWeightPct + manual × (100 − AutoWeightPct); fara scor calculat (date insuficiente), doar cel manual.</summary>
    public static decimal? FinalScore(decimal? calculated, decimal? manual, byte autoWeightPct) =>
        (calculated, manual) switch
        {
            ({ } c, { } m) => Indicator.Round((c * autoWeightPct + m * (100 - autoWeightPct)) / 100m, 1),
            ({ } c, null) => c,
            (null, { } m) => m,
            _ => null,
        };

    public static SupplierClass Class(decimal? score, ScoreSettings settings) =>
        score is not { } s ? SupplierClass.InsufficientData : s >= settings.ClassAMin ? SupplierClass.A : s >= settings.ClassBMin ? SupplierClass.B : SupplierClass.C;

    /// <summary>Decizia propusa din clasa: A aprobat, B aprobat conditionat, C neaprobat.</summary>
    public static EvaluationDecision? Proposed(SupplierClass cls) => cls switch
    {
        SupplierClass.A => EvaluationDecision.Approved,
        SupplierClass.B => EvaluationDecision.ConditionallyApproved,
        SupplierClass.C => EvaluationDecision.NotApproved,
        _ => null,
    };

    /// <summary>Urmatoarea evaluare: peste frecventa din setari (implicit 12 luni); la „Aprobat conditionat”, peste 6 luni.</summary>
    public static DateOnly NextEvaluation(DateOnly validatedOn, EvaluationDecision decision, byte frequencyMonths) =>
        validatedOn.AddMonths(decision == EvaluationDecision.ConditionallyApproved ? 6 : frequencyMonths);
}

public sealed record EvaluationIndicators(int Deliveries, decimal? OtdPct, decimal? InFullPct, decimal? OtifPct, decimal? QualityIssuePct, decimal? PriceDeviationPct,
    decimal? InvoiceMatchPct, decimal? RfqResponsePct, decimal? ActualLeadTimeDays, decimal SpendRon, decimal? CalculatedScore, byte CalculatedClass);

public sealed record EvaluationHeaderDto(long Id, string? Number, int? CampaignId, int PartnerId, string PartnerName, int? BuyerUserId, DateOnly PeriodFrom, DateOnly PeriodTo,
    int Deliveries, decimal? OtdPct, decimal? InFullPct, decimal? OtifPct, decimal? QualityIssuePct, decimal? PriceDeviationPct, decimal? InvoiceMatchPct, decimal? RfqResponsePct,
    decimal? ActualLeadTimeDays, decimal SpendRon, decimal? CalculatedScore, byte CalculatedClass, decimal? ManualScore, decimal? FinalScore, byte FinalClass,
    byte? ProposedDecision, byte? Decision, string? DecisionReason, DateOnly? NextEvaluationDate, byte Status, DateTime? SubmittedAt, int? ApprovedBy, DateTime? ApprovedAt,
    string? ReturnComment, byte[] RowVersion, bool SupplierBlocked = false, string? SupplierBlockReason = null);

public sealed record EvaluationCriterionDto(long Id, int CriterionId, string Code, string Name, bool IsRequired, bool HasExpiry, byte? Rating, string? Notes, DateOnly? ExpiresOn);

public sealed record EvaluationActionDto(long Id, string Description, byte ResponsibleSide, string? Responsible, DateOnly DueDate, byte Status);

public sealed record SupplierEvaluationDetail(EvaluationHeaderDto Header, IReadOnlyList<EvaluationCriterionDto> Criteria, IReadOnlyList<EvaluationActionDto> Actions);

public sealed record SupplierEvaluationRow(long Id, string? Number, int PartnerId, string PartnerName, DateOnly PeriodFrom, DateOnly PeriodTo, decimal? CalculatedScore,
    decimal? FinalScore, byte FinalClass, byte? Decision, DateOnly? NextEvaluationDate, byte Status, int OpenActions);

public sealed record CriterionInput(int CriterionId, byte? Rating, string? Notes, DateOnly? ExpiresOn);

public sealed record EvaluationActionInput(string Description, byte ResponsibleSide, string? Responsible, DateOnly DueDate, byte Status = 1);

public sealed record EvaluationCampaignLaunched(int CampaignId, IReadOnlyList<long> EvaluationIds);

public interface ISupplierEvaluationStore
{
    Task<long> CreateAsync(int companyId, int? campaignId, int partnerId, DateOnly from, DateOnly to, EvaluationIndicators indicators, int userId, CancellationToken ct);

    Task SetIndicatorsAsync(int companyId, long id, EvaluationIndicators indicators, CancellationToken ct);

    Task<SupplierEvaluationDetail?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<IReadOnlyList<SupplierEvaluationRow>> ListAsync(int companyId, byte? status, bool all, CancellationToken ct);

    Task SaveAsync(int companyId, long id, IReadOnlyList<CriterionInput> criteria, IReadOnlyList<EvaluationActionInput> actions, decimal? manual, decimal? final,
        SupplierClass finalClass, EvaluationDecision? proposed, EvaluationDecision? decision, string? reason, byte[]? rowVersion, int userId, CancellationToken ct);

    Task SetStatusAsync(int companyId, long id, byte from, byte to, string? number, string? comment, DateOnly? next, int userId, CancellationToken ct);

    Task<(int CampaignId, IReadOnlyList<int> Partners)> CreateCampaignAsync(int companyId, string name, DateOnly from, DateOnly to, int userId, CancellationToken ct);

    Task<(byte AutoWeightPct, byte FrequencyMonths)> GetEvaluationSettingsAsync(int companyId, CancellationToken ct);
}

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.PerformanceView)]
public sealed record ListSupplierEvaluations(byte? Status = null, bool All = false) : IQuery<IReadOnlyList<SupplierEvaluationRow>>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.PerformanceView)]
public sealed record GetSupplierEvaluation(long Id) : IQuery<SupplierEvaluationDetail>;

/// <summary>O evaluare in afara campaniei (implicit ultimele 12 luni incheiate), cu indicatorii copiati.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.EvaluationEdit)]
[Audited("Purch.SupplierEvaluation.Create")]
public sealed record CreateSupplierEvaluation(int PartnerId, DateOnly? PeriodFrom = null, DateOnly? PeriodTo = null) : ICommand<long>;

/// <summary>Campania (A7 4.2 pasii 1–2): evaluarile in ciorna pentru furnizorii eligibili sau cei dati.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.EvaluationCampaign)]
[Audited("Purch.SupplierEvaluation.Campaign")]
public sealed record LaunchEvaluationCampaign(string Name, DateOnly? PeriodFrom = null, DateOnly? PeriodTo = null, IReadOnlyList<int>? PartnerIds = null)
    : ICommand<EvaluationCampaignLaunched>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.EvaluationEdit)]
[Audited("Purch.SupplierEvaluation.Refresh")]
public sealed record RefreshEvaluationIndicators(long Id) : ICommand<int>;

/// <summary>Notarea criteriilor, decizia (alta decat cea propusa cere motiv, 53804) si planul de actiuni; doar in ciorna (53807).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.EvaluationEdit)]
[Audited("Purch.SupplierEvaluation.Save")]
public sealed record SaveSupplierEvaluation(long Id, IReadOnlyList<CriterionInput> Criteria, EvaluationDecision? Decision, string? DecisionReason,
    IReadOnlyList<EvaluationActionInput> Actions, byte[]? RowVersion = null) : ICommand<EvaluationHeaderDto>;

/// <summary>Trimiterea la aprobare: criteriile obligatorii notate (53806), planul de actiuni la „Aprobat conditionat” (53805); numarul EVF.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.EvaluationEdit)]
[Audited("Purch.SupplierEvaluation.Submit")]
public sealed record SubmitSupplierEvaluation(long Id) : ICommand<string>;

/// <summary>Validarea de catre seful de achizitii (A7 3.3): decizia se aplica (blocarea furnizorului la „Neaprobat”), EvaluareFurnizorValidata.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.EvaluationApprove)]
[Audited("Purch.SupplierEvaluation.Approve")]
public sealed record ApproveSupplierEvaluation(long Id) : ICommand<DateOnly>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.EvaluationApprove)]
[Audited("Purch.SupplierEvaluation.Return")]
public sealed record ReturnSupplierEvaluation(long Id, string Comment) : ICommand<int>;

internal static class EvaluationErrors
{
    public static ErpException NotFound() => new(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Evaluarea nu există.");

    public static ErpException Code(ErpErrorKind kind, string code, string message) => new(kind, code, message);
}

/// <summary>Indicatorii evaluarii din instantaneele lunare ale perioadei (A7 3.3).</summary>
public sealed class EvaluationIndicatorSource(ISupplierPerformanceStore performance)
{
    public async Task<EvaluationIndicators> GetAsync(int companyId, int partnerId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var settings = await performance.GetScoreSettingsAsync(companyId, ct).ConfigureAwait(false);
        var months = await performance.GetMonthsAsync(companyId, from, to, [partnerId], null, ct).ConfigureAwait(false);
        var sums = months.Aggregate(PerformanceSums.Zero, (a, m) => a.Add(m.Sums));
        var s = SupplierScoreRules.Dto(partnerId, from, to, sums, settings);
        return new EvaluationIndicators(s.Deliveries, s.OtdPct, s.InFullPct, s.OtifPct, s.QualityIssuePct, s.PriceDeviationPct, s.InvoiceMatchPct, s.RfqResponsePct,
            s.ActualLeadTimeDays, sums.InvoicedNetRon, s.Score, (byte)s.Class);
    }

    /// <summary>Perioada implicita: ultimele 12 luni incheiate.</summary>
    public static (DateOnly From, DateOnly To) DefaultPeriod(DateOnly today)
    {
        var firstOfMonth = new DateOnly(today.Year, today.Month, 1);
        return (firstOfMonth.AddMonths(-12), firstOfMonth.AddDays(-1));
    }
}

internal sealed class ListSupplierEvaluationsHandler(ISupplierEvaluationStore store, ICurrentContext context) : IQueryHandler<ListSupplierEvaluations, IReadOnlyList<SupplierEvaluationRow>>
{
    public Task<IReadOnlyList<SupplierEvaluationRow>> Handle(ListSupplierEvaluations request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.Status, request.All, cancellationToken);
}

internal sealed class GetSupplierEvaluationHandler(ISupplierEvaluationStore store, ICurrentContext context) : IQueryHandler<GetSupplierEvaluation, SupplierEvaluationDetail>
{
    public async Task<SupplierEvaluationDetail> Handle(GetSupplierEvaluation request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw EvaluationErrors.NotFound();
}

internal sealed class CreateSupplierEvaluationHandler(ISupplierEvaluationStore store, EvaluationIndicatorSource indicators, ICurrentContext context, TimeProvider time)
    : ICommandHandler<CreateSupplierEvaluation, long>
{
    public async Task<long> Handle(CreateSupplierEvaluation request, CancellationToken cancellationToken)
    {
        var (defFrom, defTo) = EvaluationIndicatorSource.DefaultPeriod(OrderDays.Today(time));
        var (from, to) = (request.PeriodFrom ?? defFrom, request.PeriodTo ?? defTo);
        var data = await indicators.GetAsync(context.CompanyId, request.PartnerId, from, to, cancellationToken).ConfigureAwait(false);
        return await store.CreateAsync(context.CompanyId, null, request.PartnerId, from, to, data, context.UserId, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class LaunchEvaluationCampaignHandler(ISupplierEvaluationStore store, EvaluationIndicatorSource indicators, ICurrentContext context, TimeProvider time)
    : ICommandHandler<LaunchEvaluationCampaign, EvaluationCampaignLaunched>
{
    public async Task<EvaluationCampaignLaunched> Handle(LaunchEvaluationCampaign request, CancellationToken cancellationToken)
    {
        var (defFrom, defTo) = EvaluationIndicatorSource.DefaultPeriod(OrderDays.Today(time));
        var (from, to) = (request.PeriodFrom ?? defFrom, request.PeriodTo ?? defTo);
        var (campaign, eligible) = await store.CreateCampaignAsync(context.CompanyId, request.Name.Trim(), from, to, context.UserId, cancellationToken).ConfigureAwait(false);
        var ids = new List<long>();
        foreach (var partner in request.PartnerIds ?? eligible)
        {
            var data = await indicators.GetAsync(context.CompanyId, partner, from, to, cancellationToken).ConfigureAwait(false);
            ids.Add(await store.CreateAsync(context.CompanyId, campaign, partner, from, to, data, context.UserId, cancellationToken).ConfigureAwait(false));
        }

        return new EvaluationCampaignLaunched(campaign, ids);
    }
}

internal sealed class RefreshEvaluationIndicatorsHandler(ISupplierEvaluationStore store, EvaluationIndicatorSource indicators, ICurrentContext context)
    : ICommandHandler<RefreshEvaluationIndicators, int>
{
    public async Task<int> Handle(RefreshEvaluationIndicators request, CancellationToken cancellationToken)
    {
        var e = (await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw EvaluationErrors.NotFound()).Header;
        var data = await indicators.GetAsync(context.CompanyId, e.PartnerId, e.PeriodFrom, e.PeriodTo, cancellationToken).ConfigureAwait(false);
        await store.SetIndicatorsAsync(context.CompanyId, request.Id, data, cancellationToken).ConfigureAwait(false);
        return 1;
    }
}

internal sealed class SaveSupplierEvaluationHandler(ISupplierEvaluationStore store, ISupplierPerformanceStore performance, ICurrentContext context)
    : ICommandHandler<SaveSupplierEvaluation, EvaluationHeaderDto>
{
    public async Task<EvaluationHeaderDto> Handle(SaveSupplierEvaluation request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var detail = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw EvaluationErrors.NotFound();
        if (detail.Header.Status != EvaluationStatus.Draft)
        {
            throw EvaluationErrors.Code(ErpErrorKind.Conflict, "PURCH_EVALUATION_NOT_EDITABLE", "Evaluarea trimisă sau validată nu se mai modifică.");
        }

        if (request.Criteria.Any(c => c.Rating is not null and (< 1 or > 5)))
        {
            throw new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["criteria"] = ["Criteriile se notează de la 1 la 5."] });
        }

        // Criteriul trimis fără notă rămâne nenotat, ca în procedură; numai cele netrimise își păstrează nota în scor.
        var ratings = detail.Criteria.Select(c => request.Criteria.FirstOrDefault(x => x.CriterionId == c.CriterionId) is { } given ? given.Rating : c.Rating);
        var (autoWeight, _) = await store.GetEvaluationSettingsAsync(companyId, cancellationToken).ConfigureAwait(false);
        var settings = await performance.GetScoreSettingsAsync(companyId, cancellationToken).ConfigureAwait(false);
        var manual = EvaluationRules.ManualScore(ratings);
        var final = EvaluationRules.FinalScore(detail.Header.CalculatedScore, manual, autoWeight);
        var cls = EvaluationRules.Class(final, settings);
        var proposed = EvaluationRules.Proposed(cls);
        if (request.Decision is { } decision && decision != proposed && string.IsNullOrWhiteSpace(request.DecisionReason))
        {
            throw EvaluationErrors.Code(ErpErrorKind.Validation, "PURCH_EVALUATION_DECISION_REASON", "Decizia diferă de cea propusă din clasă; motivul este obligatoriu.");
        }

        await store.SaveAsync(companyId, request.Id, request.Criteria, request.Actions, manual, final, cls, proposed, request.Decision ?? proposed, request.DecisionReason,
            request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        return (await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false))!.Header;
    }
}

/// <summary>Scorul manual al notelor alese in formular, inainte de salvare (UI-05), cu formula evaluarii (A7 3.3).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.EvaluationEdit)]
public sealed record PreviewEvaluationScore(IReadOnlyList<byte?> Ratings) : IQuery<EvaluationScorePreview>;

public sealed record EvaluationScorePreview(decimal? ManualScore);

internal sealed class PreviewEvaluationScoreValidator : AbstractValidator<PreviewEvaluationScore>
{
    public PreviewEvaluationScoreValidator()
    {
        RuleFor(x => x.Ratings).NotNull();
        RuleForEach(x => x.Ratings).Must(r => r is null or (>= 1 and <= 5)).WithMessage("Criteriile se notează de la 1 la 5.");
    }
}

internal sealed class PreviewEvaluationScoreHandler : IQueryHandler<PreviewEvaluationScore, EvaluationScorePreview>
{
    public Task<EvaluationScorePreview> Handle(PreviewEvaluationScore request, CancellationToken cancellationToken) =>
        Task.FromResult(new EvaluationScorePreview(EvaluationRules.ManualScore(request.Ratings)));
}

internal sealed class SubmitSupplierEvaluationHandler(ISupplierEvaluationStore store, INumberSeriesService numbers, ICurrentContext context, TimeProvider time)
    : ICommandHandler<SubmitSupplierEvaluation, string>
{
    public async Task<string> Handle(SubmitSupplierEvaluation request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var detail = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw EvaluationErrors.NotFound();
        EvaluationChecks.Complete(detail);
        var number = detail.Header.Number
            ?? (await numbers.NextAsync(companyId, PurchaseDocumentTypes.SupplierEvaluation, OrderDays.Today(time), cancellationToken).ConfigureAwait(false)).Formatted;
        await store.SetStatusAsync(companyId, request.Id, EvaluationStatus.Draft, EvaluationStatus.Submitted, number, null, null, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        return number;
    }
}

internal static class EvaluationChecks
{
    public static void Complete(SupplierEvaluationDetail detail)
    {
        if (detail.Criteria.Any(c => c.IsRequired && c.Rating is null))
        {
            throw EvaluationErrors.Code(ErpErrorKind.Validation, "PURCH_EVALUATION_CRITERIA_INCOMPLETE", "Criteriile obligatorii nu sunt toate notate.");
        }

        if (detail.Header.Decision is null)
        {
            throw EvaluationErrors.Code(ErpErrorKind.Validation, "PURCH_EVALUATION_DECISION_REASON", "Evaluarea nu are decizie.");
        }

        if (detail.Header.Decision == (byte)EvaluationDecision.ConditionallyApproved && detail.Actions.Count == 0)
        {
            throw EvaluationErrors.Code(ErpErrorKind.Validation, "PURCH_EVALUATION_ACTIONS_REQUIRED", "Decizia „Aprobat condiționat” cere planul de acțiuni.");
        }
    }
}

internal sealed class ApproveSupplierEvaluationHandler(ISupplierEvaluationStore store, IOutbox outbox, ICurrentContext context, TimeProvider time)
    : ICommandHandler<ApproveSupplierEvaluation, DateOnly>
{
    public async Task<DateOnly> Handle(ApproveSupplierEvaluation request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var detail = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw EvaluationErrors.NotFound();
        EvaluationChecks.Complete(detail);
        var h = detail.Header;
        var decision = (EvaluationDecision)h.Decision!.Value;
        var (_, frequency) = await store.GetEvaluationSettingsAsync(companyId, cancellationToken).ConfigureAwait(false);
        var next = EvaluationRules.NextEvaluation(OrderDays.Today(time), decision, frequency);
        await store.SetStatusAsync(companyId, request.Id, EvaluationStatus.Submitted, EvaluationStatus.Validated, null, null, next, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        await outbox.EnqueueAsync(new EvaluareFurnizorValidata(h.Id, h.PartnerId, h.FinalScore, h.FinalClass, (byte)decision, next)
            { CompanyId = companyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        if (decision == EvaluationDecision.NotApproved)
        {
            await outbox.EnqueueAsync(new FurnizorBlocat(h.PartnerId, true, $"Evaluare {h.Number}: neaprobat") { CompanyId = companyId, CorrelationId = context.CorrelationId },
                cancellationToken).ConfigureAwait(false);
        }

        return next;
    }
}

internal sealed class ReturnSupplierEvaluationHandler(ISupplierEvaluationStore store, ICurrentContext context) : ICommandHandler<ReturnSupplierEvaluation, int>
{
    public async Task<int> Handle(ReturnSupplierEvaluation request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Comment))
        {
            throw new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["comment"] = ["Observațiile sunt obligatorii la returnare."] });
        }

        await store.SetStatusAsync(context.CompanyId, request.Id, EvaluationStatus.Submitted, EvaluationStatus.Draft, null, request.Comment.Trim(), null, context.UserId,
            cancellationToken).ConfigureAwait(false);
        return 1;
    }
}
