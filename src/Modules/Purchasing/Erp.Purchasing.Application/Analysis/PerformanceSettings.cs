using Erp.Core.Contracts;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Analysis;

// Setarile performantei si criteriile evaluarii in interfata (02.04 A7 3.3, 3.6; SavePerformanceSettings, SaveEvaluationCriteria).

/// <summary>Setarile A7 de pe PurchaseSettings; RowVersion e a randului de setari (comuna cu setarile generale si cu ale receptiei).</summary>
public sealed record PerformanceSettingsDto(byte OtdEarlyDays, byte OtdLateDays, decimal CompleteTolerancePct, byte ScoreWeightDelivery, byte ScoreWeightQuality,
    byte ScoreWeightPrice, byte ScoreWeightInvoicing, byte ScoreWeightResponsiveness, decimal ClassAMin, decimal ClassBMin, short MinDeliveriesForScore,
    decimal LeadTimeProposalDays, byte EvaluationFrequencyMonths, decimal EvaluationMinSpendRon, byte AutoWeightPct, byte BuyerDataScope, decimal SingleSourceSharePct,
    byte[] RowVersion);

/// <summary>Un criteriu manual al evaluarii; Id gol = criteriu nou. UsedCount = in cate evaluari apare (doar la citire).</summary>
public sealed record EvaluationCriterionDefDto(int? Id, string Code, string Name, bool IsRequired, bool HasExpiry, short SortOrder, bool IsActive, int UsedCount = 0);

public interface IPerformanceSettingsStore
{
    Task<PerformanceSettingsDto> GetAsync(int companyId, CancellationToken ct);

    /// <summary>53803 ponderi sau clase, 53008 alte intervale, 53014 versiune, 53015 firma fara setari.</summary>
    Task<byte[]> SaveAsync(int companyId, PerformanceSettingsDto settings, int userId, CancellationToken ct);

    Task<IReadOnlyList<EvaluationCriterionDefDto>> ListCriteriaAsync(int companyId, CancellationToken ct);

    /// <summary>Lista completa; lipsa unui criteriu il dezactiveaza (53811 cod repetat, 53015 criteriu strain). Intoarce numarul criteriilor active.</summary>
    Task<int> SaveCriteriaAsync(int companyId, IReadOnlyList<EvaluationCriterionDefDto> criteria, CancellationToken ct);
}

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.PerformanceView)]
public sealed record GetPerformanceSettings : IQuery<PerformanceSettingsDto>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.PerformanceSettings)]
[Audited("Purch.PerformanceSettings.Save")]
public sealed record SavePerformanceSettings(byte OtdEarlyDays, byte OtdLateDays, decimal CompleteTolerancePct, byte ScoreWeightDelivery, byte ScoreWeightQuality,
    byte ScoreWeightPrice, byte ScoreWeightInvoicing, byte ScoreWeightResponsiveness, decimal ClassAMin, decimal ClassBMin, short MinDeliveriesForScore,
    decimal LeadTimeProposalDays, byte EvaluationFrequencyMonths, decimal EvaluationMinSpendRon, byte AutoWeightPct, byte BuyerDataScope, decimal SingleSourceSharePct,
    byte[] RowVersion) : ICommand<byte[]>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.PerformanceView)]
public sealed record GetEvaluationCriteria : IQuery<IReadOnlyList<EvaluationCriterionDefDto>>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.PerformanceSettings)]
[Audited("Purch.EvaluationCriteria.Save")]
public sealed record SaveEvaluationCriteria(IReadOnlyList<EvaluationCriterionDefDto> Criteria) : ICommand<int>;

internal sealed class SavePerformanceSettingsValidator : AbstractValidator<SavePerformanceSettings>
{
    public SavePerformanceSettingsValidator()
    {
        RuleFor(x => x).Must(x => x.ScoreWeightDelivery + x.ScoreWeightQuality + x.ScoreWeightPrice + x.ScoreWeightInvoicing + x.ScoreWeightResponsiveness == 100)
            .WithName("scoreWeightDelivery").WithMessage("Ponderile notelor trebuie să dea împreună 100.").WithErrorCode("PURCH_SCORE_WEIGHTS_INVALID");
        RuleFor(x => x.ClassAMin).LessThanOrEqualTo(100m).WithMessage("Pragul clasei A este cel mult 100.");
        RuleFor(x => x.ClassBMin).GreaterThanOrEqualTo(0m).LessThan(x => x.ClassAMin).WithMessage("Pragul clasei B este între 0 și pragul clasei A.")
            .WithErrorCode("PURCH_SCORE_WEIGHTS_INVALID");
        RuleFor(x => x.OtdEarlyDays).LessThanOrEqualTo((byte)30).WithMessage("Cel mult 30 de zile.");
        RuleFor(x => x.OtdLateDays).LessThanOrEqualTo((byte)30).WithMessage("Cel mult 30 de zile.");
        RuleFor(x => x.CompleteTolerancePct).InclusiveBetween(0m, 100m).WithMessage("Toleranța este între 0 și 100%.");
        RuleFor(x => x.MinDeliveriesForScore).InclusiveBetween((short)1, (short)1000).WithMessage("Numărul minim de livrări este între 1 și 1.000.");
        RuleFor(x => x.LeadTimeProposalDays).InclusiveBetween(0m, 365m).WithMessage("Diferența este între 0 și 365 de zile.");
        RuleFor(x => x.EvaluationFrequencyMonths).InclusiveBetween((byte)1, (byte)60).WithMessage("Frecvența este între 1 și 60 de luni.");
        RuleFor(x => x.EvaluationMinSpendRon).GreaterThanOrEqualTo(0m).WithMessage("Pragul de achiziții nu poate fi negativ.");
        RuleFor(x => x.AutoWeightPct).LessThanOrEqualTo((byte)100).WithMessage("Ponderea este între 0 și 100%.");
        RuleFor(x => x.BuyerDataScope).Must(v => v is 0 or 1).WithMessage("Vizibilitatea este „toți văd tot” sau „fiecare achizitor vede furnizorii lui”.");
        RuleFor(x => x.SingleSourceSharePct).InclusiveBetween(0m, 100m).WithMessage("Pragul este între 0 și 100%.");
        RuleFor(x => x.RowVersion).NotEmpty().WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class SaveEvaluationCriteriaValidator : AbstractValidator<SaveEvaluationCriteria>
{
    public SaveEvaluationCriteriaValidator()
    {
        RuleForEach(x => x.Criteria).ChildRules(c =>
        {
            c.RuleFor(x => x.Code).NotEmpty().MaximumLength(30).Matches("^[A-Za-z0-9_]+$").WithMessage("Codul are litere, cifre și „_”, cel mult 30 de caractere.");
            c.RuleFor(x => x.Name).NotEmpty().MaximumLength(200).WithMessage("Numele este obligatoriu (cel mult 200 de caractere).");
        });
        RuleFor(x => x.Criteria).Must(c => c.Select(x => x.Code.Trim().ToUpperInvariant()).Distinct(StringComparer.Ordinal).Count() == c.Count)
            .WithMessage("Codul unui criteriu apare de două ori.");
        RuleFor(x => x.Criteria).Must(c => c.Any(x => x.IsActive)).WithMessage("Păstrați cel puțin un criteriu activ.");
    }
}

/// <summary>Ca la setările recepției: firma neactivată primește setările la prima deschidere, ca ecranul să aibă o versiune reală de salvat.</summary>
internal sealed class GetPerformanceSettingsHandler(IPerformanceSettingsStore store, Settings.IPurchaseSettingsStore settings, ICurrentContext context)
    : IQueryHandler<GetPerformanceSettings, PerformanceSettingsDto>
{
    public async Task<PerformanceSettingsDto> Handle(GetPerformanceSettings request, CancellationToken cancellationToken)
    {
        await settings.EnsureAsync(context.CompanyId, context.UserId, cancellationToken).ConfigureAwait(false);
        return await store.GetAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class SavePerformanceSettingsHandler(IPerformanceSettingsStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SavePerformanceSettings, byte[]>
{
    public async Task<byte[]> Handle(SavePerformanceSettings r, CancellationToken cancellationToken)
    {
        var settings = new PerformanceSettingsDto(r.OtdEarlyDays, r.OtdLateDays, r.CompleteTolerancePct, r.ScoreWeightDelivery, r.ScoreWeightQuality, r.ScoreWeightPrice,
            r.ScoreWeightInvoicing, r.ScoreWeightResponsiveness, r.ClassAMin, r.ClassBMin, r.MinDeliveriesForScore, r.LeadTimeProposalDays, r.EvaluationFrequencyMonths,
            r.EvaluationMinSpendRon, r.AutoWeightPct, r.BuyerDataScope, r.SingleSourceSharePct, r.RowVersion);
        var before = await store.GetAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var version = await store.SaveAsync(context.CompanyId, settings, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.PerformanceSettings", context.CompanyId, new { Before = before with { RowVersion = [] }, After = settings with { RowVersion = [] } });
        return version;
    }
}

internal sealed class GetEvaluationCriteriaHandler(IPerformanceSettingsStore store, ICurrentContext context) : IQueryHandler<GetEvaluationCriteria, IReadOnlyList<EvaluationCriterionDefDto>>
{
    public Task<IReadOnlyList<EvaluationCriterionDefDto>> Handle(GetEvaluationCriteria request, CancellationToken cancellationToken) =>
        store.ListCriteriaAsync(context.CompanyId, cancellationToken);
}

internal sealed class SaveEvaluationCriteriaHandler(IPerformanceSettingsStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveEvaluationCriteria, int>
{
    public async Task<int> Handle(SaveEvaluationCriteria request, CancellationToken cancellationToken)
    {
        var active = await store.SaveCriteriaAsync(context.CompanyId, request.Criteria, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.EvaluationCriteria", context.CompanyId, new { Criteria = request.Criteria.Select(c => new { c.Id, c.Code, c.Name, c.IsRequired, c.IsActive }), Active = active });
        return active;
    }
}
