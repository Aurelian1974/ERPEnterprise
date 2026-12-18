using Erp.Core.Contracts;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Pricing;

// Vanzari V2.2 (02.03, V2 3.6, 3.10): regulile de discount (ciorna, activare, suspendare), setarile de pret ale firmei si citirea candidatilor motorului.

/// <summary>Regulile candidate ale unei cereri de pret, cu setarile firmei si plafonul autorului (sales.usp_DiscountRule_Candidates).</summary>
public sealed record DiscountCandidates(IReadOnlyList<DiscountRuleData> Rules, PricingPolicy Policy);

public sealed record DiscountRuleListItem(int Id, string Code, string Name, DiscountKind Kind, DiscountLevel Level, DiscountCalc Calc, decimal? Value, decimal? MaxValue,
    bool IsPromotion, short Priority, DateOnly ValidFrom, DateOnly? ValidTo, DiscountRuleStatus Status, int TierCount, int TargetCount);

/// <summary>O conditie a regulii: tipul (1–8 pe client, 9 varianta, 10 model, 13 grupa de articole), tinta si excluderea.</summary>
public sealed record DiscountTargetDto(byte TargetKind, int TargetId, bool IsExcluded, string? TargetName = null);

public sealed record DiscountRuleDto(int Id, string Code, string Name, DiscountKind Kind, DiscountLevel Level, DiscountCalc Calc, decimal? Value, bool IsEditable,
    decimal? MaxValue, byte? TierBasis, string? CurrencyCode, bool IsPromotion, string? ExclusiveGroup, short Priority, DiscountPresentation? Presentation,
    byte DocumentTypes, int? PaymentMethodId, decimal? MinDocumentAmount, decimal? BuyQty, int? FreeItemVariantId, string? FreeItemVariantCode, decimal? FreeQty,
    decimal? MaxFreeQty, byte? FreeGoodsVatTreatment, DateOnly ValidFrom, DateOnly? ValidTo, DiscountRuleStatus Status, string? Notes, byte[] RowVersion,
    IReadOnlyList<DiscountTargetDto> Targets, IReadOnlyList<DiscountTier> Tiers, IReadOnlyList<int> RoleIds);

/// <summary>Regula scrisa: starea si valabilitatea ei, pentru evenimentul RegulaDiscountModificata.</summary>
public sealed record DiscountRuleSaved(int Id, string Code, DiscountRuleStatus Status, DateOnly ValidFrom, DateOnly? ValidTo, byte[] RowVersion);

/// <summary>Setarile de pret ale firmei (V2 3.10).</summary>
public sealed record PriceSettingsDto(byte PriceDateBasis, byte LineDiscountCombination, bool PromotionsExclusive, byte DefaultDiscountPresentation,
    decimal MaxTotalDiscountPct, decimal MinMarginPct, byte BelowMarginAction, byte BelowCostAction, bool RequireOverrideReason, bool RebateAccrualEnabled,
    byte[] RowVersion);

/// <summary>Un rol care poate primi o regula optionala.</summary>
public sealed record DiscountRoleDto(int Id, string Code, string Name);

/// <summary>Accesul la date al discounturilor (sales.usp_DiscountRule_*, sales.usp_PriceSettings_*).</summary>
public interface IDiscountStore
{
    Task<DiscountCandidates> CandidatesAsync(PriceRequest request, CancellationToken ct);

    Task<IReadOnlyList<DiscountRuleListItem>> ListAsync(int companyId, string? search, DateOnly today, CancellationToken ct);

    Task<DiscountRuleDto?> GetAsync(int companyId, int id, DateOnly today, CancellationToken ct);

    Task<DiscountRuleSaved> SaveAsync(int companyId, SaveDiscountRule rule, int userId, CancellationToken ct);

    Task<DiscountRuleSaved> SetStatusAsync(int companyId, int id, DiscountRuleStatus status, byte[] rowVersion, int userId, CancellationToken ct);

    Task<IReadOnlyList<DiscountRoleDto>> RolesAsync(CancellationToken ct);

    Task<PriceSettingsDto> GetSettingsAsync(int companyId, CancellationToken ct);

    Task<SalesSaved> SaveSettingsAsync(int companyId, SavePriceSettings settings, int userId, CancellationToken ct);
}

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DiscountView)]
public sealed record GetDiscountRules(string? Search = null) : IQuery<IReadOnlyList<DiscountRuleListItem>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DiscountView)]
public sealed record GetDiscountRule(int Id) : IQuery<DiscountRuleDto>;

/// <summary>
/// Simularea bonusului in marfa din formularul regulii (macheta v2-04), inainte de salvare (UI-05): cantitati de exemplu in jurul celei de cumparat, cu
/// marfa gratuita, plafonul pe document si discountul efectiv.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DiscountView)]
public sealed record SimulateFreeGoods(decimal BuyQty, decimal FreeQty, decimal? MaxFreeQty) : IQuery<IReadOnlyList<FreeGoodsSimulationRow>>;

/// <summary>Times: de cate ori se implineste cantitatea de cumparat; EffectivePct: marfa gratuita raportata la toata marfa livrata.</summary>
public sealed record FreeGoodsSimulationRow(decimal Qty, decimal Times, decimal FreeQty, bool IsCapped, decimal EffectivePct);

internal sealed class SimulateFreeGoodsValidator : AbstractValidator<SimulateFreeGoods>
{
    public SimulateFreeGoodsValidator()
    {
        RuleFor(x => x.BuyQty).InclusiveBetween(0.000001m, 1_000_000_000m).WithMessage("Cantitatea de cumpărat este pozitivă.");
        RuleFor(x => x.FreeQty).InclusiveBetween(0.000001m, 1_000_000_000m).WithMessage("Cantitatea gratuită este pozitivă.");
        RuleFor(x => x.MaxFreeQty).GreaterThanOrEqualTo(0m);
    }
}

/// <summary>Bonusul in marfa al unei cantitati (V2 3.6.1): doar multiplii intregi ai cantitatii de cumparat.</summary>
internal static class FreeGoods
{
    private static readonly decimal[] Examples = [4m, 12m, 5.67m, 50m];

    public static decimal Earned(decimal qty, decimal buyQty, decimal freeQty) => Math.Floor(qty / buyQty) * freeQty;

    public static IReadOnlyList<FreeGoodsSimulationRow> Simulate(SimulateFreeGoods request) =>
    [
        .. Examples.Select(k =>
        {
            // NET-14, exceptie: exemplele simularii sunt cantitati intregi de cumparat, nu valori de document
            var qty = decimal.Round(request.BuyQty * k, 0, MidpointRounding.AwayFromZero);
            var earned = Earned(qty, request.BuyQty, request.FreeQty);
            var free = request.MaxFreeQty is { } cap ? Math.Min(earned, cap) : earned;
            return new FreeGoodsSimulationRow(qty, Math.Floor(qty / request.BuyQty), free, free < earned,
                qty + free == 0m ? 0m : Indicator.Round(free / (qty + free) * 100m, 1));
        }),
    ];
}

/// <summary>Rolurile carora li se poate da o regula optionala.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DiscountManage)]
public sealed record GetDiscountRoles : IQuery<IReadOnlyList<DiscountRoleDto>>;

/// <summary>
/// Regula de discount (V2 3.6): antetul, conditiile, pragurile si rolurile se scriu impreuna. Regula noua e ciorna. Date invalide: 52109; cod duplicat
/// (fara diferenta de majuscule): 52021; versiune diferita: 52017.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DiscountManage)]
[Audited("Sales.DiscountRule.Save")]
public sealed record SaveDiscountRule(int? Id, string Code, string Name, DiscountKind Kind, DiscountLevel Level, DiscountCalc Calc, decimal? Value, bool IsEditable,
    decimal? MaxValue, byte? TierBasis, string? CurrencyCode, bool IsPromotion, string? ExclusiveGroup, short Priority, DiscountPresentation? Presentation,
    byte DocumentTypes, int? PaymentMethodId, decimal? MinDocumentAmount, decimal? BuyQty, int? FreeItemVariantId, decimal? FreeQty, decimal? MaxFreeQty,
    byte? FreeGoodsVatTreatment, DateOnly ValidFrom, DateOnly? ValidTo, string? Notes, IReadOnlyList<DiscountTargetDto>? Targets, IReadOnlyList<DiscountTier>? Tiers,
    IReadOnlyList<int>? RoleIds, byte[]? RowVersion) : ICommand<SalesSaved>;

/// <summary>Activeaza (2) sau suspenda (3) regula; publica RegulaDiscountModificata.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DiscountManage)]
[Audited("Sales.DiscountRule.SetStatus")]
public sealed record SetDiscountRuleStatus(int Id, DiscountRuleStatus Status, byte[] RowVersion) : ICommand<SalesSaved>;

[Module(SalesModule.Code)]
[AuthenticatedUser]
public sealed record GetPriceSettings : IQuery<PriceSettingsDto>;

/// <summary>Salveaza setarile de pret (V2 3.10). Valori in afara listelor: 52011; versiune diferita: 52017.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.SettingsManage)]
[Audited("Sales.PriceSettings.Save")]
public sealed record SavePriceSettings(byte PriceDateBasis, byte LineDiscountCombination, bool PromotionsExclusive, byte DefaultDiscountPresentation,
    decimal MaxTotalDiscountPct, decimal MinMarginPct, byte BelowMarginAction, byte BelowCostAction, bool RequireOverrideReason, bool RebateAccrualEnabled,
    byte[] RowVersion) : ICommand<SalesSaved>;

internal sealed class SaveDiscountRuleValidator : AbstractValidator<SaveDiscountRule>
{
    public SaveDiscountRuleValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(20);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Kind).IsInEnum();
        RuleFor(x => x.Level).IsInEnum();
        RuleFor(x => x.Calc).IsInEnum();
        RuleFor(x => x.DocumentTypes).InclusiveBetween((byte)1, (byte)31).WithMessage("Alegeți cel puțin un fel de document.");
        RuleFor(x => x.ExclusiveGroup).MaximumLength(20);
        RuleFor(x => x.Notes).MaximumLength(500);
        RuleFor(x => x.ValidTo).GreaterThanOrEqualTo(x => x.ValidFrom).When(x => x.ValidTo is not null).WithMessage("Sfârșitul valabilității e după început.");
        RuleFor(x => x.Value).InclusiveBetween(0m, 100m).When(x => x.Calc == DiscountCalc.Percent && x.Value is not null).WithMessage("Procentul este între 0 și 100.");
        RuleFor(x => x.Tiers).Must(t => t is null || t.Select(x => x.Threshold).Distinct().Count() == t.Count).WithMessage("Pragurile sunt unice și crescătoare.");
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null);
    }
}

internal sealed class SavePriceSettingsValidator : AbstractValidator<SavePriceSettings>
{
    public SavePriceSettingsValidator()
    {
        RuleFor(x => x.PriceDateBasis).InclusiveBetween((byte)1, (byte)2);
        RuleFor(x => x.LineDiscountCombination).InclusiveBetween((byte)1, (byte)2);
        RuleFor(x => x.DefaultDiscountPresentation).InclusiveBetween((byte)1, (byte)3);
        RuleFor(x => x.MaxTotalDiscountPct).InclusiveBetween(0m, 100m);
        RuleFor(x => x.MinMarginPct).InclusiveBetween(-100m, 100m);
        RuleFor(x => x.BelowMarginAction).InclusiveBetween((byte)1, (byte)3);
        RuleFor(x => x.BelowCostAction).InclusiveBetween((byte)2, (byte)3);
        RuleFor(x => x.RowVersion).NotEmpty();
    }
}

internal sealed class GetDiscountRulesHandler(IDiscountStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetDiscountRules, IReadOnlyList<DiscountRuleListItem>>
{
    public Task<IReadOnlyList<DiscountRuleListItem>> Handle(GetDiscountRules request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.Search, SalesDays.Today(time), cancellationToken);
}

internal sealed class GetDiscountRuleHandler(IDiscountStore store, ICurrentContext context, TimeProvider time) : IQueryHandler<GetDiscountRule, DiscountRuleDto>
{
    public async Task<DiscountRuleDto> Handle(GetDiscountRule request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
        ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Regula de discount nu există.");
}

internal sealed class SimulateFreeGoodsHandler : IQueryHandler<SimulateFreeGoods, IReadOnlyList<FreeGoodsSimulationRow>>
{
    public Task<IReadOnlyList<FreeGoodsSimulationRow>> Handle(SimulateFreeGoods request, CancellationToken cancellationToken) =>
        Task.FromResult(FreeGoods.Simulate(request));
}

internal sealed class GetDiscountRolesHandler(IDiscountStore store) : IQueryHandler<GetDiscountRoles, IReadOnlyList<DiscountRoleDto>>
{
    public Task<IReadOnlyList<DiscountRoleDto>> Handle(GetDiscountRoles request, CancellationToken cancellationToken) => store.RolesAsync(cancellationToken);
}

internal sealed class SaveDiscountRuleHandler(IDiscountStore store, IOutbox outbox, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveDiscountRule, SalesSaved>
{
    public async Task<SalesSaved> Handle(SaveDiscountRule request, CancellationToken cancellationToken)
    {
        var saved = await store.SaveAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DiscountRule", saved.Id, new { request.Code, request.Kind, request.Level, request.Calc, request.Value, request.ValidFrom, request.ValidTo });
        if (saved.Status != DiscountRuleStatus.Draft)
        {
            // Schimbarea unei reguli deja activate (V2 5.1).
            await DiscountEvents.ChangedAsync(outbox, context, saved, cancellationToken).ConfigureAwait(false);
        }

        return new SalesSaved(saved.Id, saved.RowVersion);
    }
}

internal sealed class SetDiscountRuleStatusHandler(IDiscountStore store, IOutbox outbox, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SetDiscountRuleStatus, SalesSaved>
{
    public async Task<SalesSaved> Handle(SetDiscountRuleStatus request, CancellationToken cancellationToken)
    {
        var saved = await store.SetStatusAsync(context.CompanyId, request.Id, request.Status, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DiscountRule", saved.Id, new { saved.Code, Status = saved.Status.ToString() });
        await DiscountEvents.ChangedAsync(outbox, context, saved, cancellationToken).ConfigureAwait(false);
        return new SalesSaved(saved.Id, saved.RowVersion);
    }
}

internal static class DiscountEvents
{
    public static Task ChangedAsync(IOutbox outbox, ICurrentContext context, DiscountRuleSaved rule, CancellationToken ct) =>
        outbox.EnqueueAsync(new RegulaDiscountModificata(rule.Id, rule.Code, rule.Status, rule.ValidFrom, rule.ValidTo)
        {
            CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
        }, ct);
}

internal sealed class GetPriceSettingsHandler(ISalesSettingsStore settings, IDiscountStore store, ICurrentContext context)
    : IQueryHandler<GetPriceSettings, PriceSettingsDto>
{
    public async Task<PriceSettingsDto> Handle(GetPriceSettings request, CancellationToken cancellationToken)
    {
        await settings.EnsureAsync(context.CompanyId, context.UserId, cancellationToken).ConfigureAwait(false);
        return await store.GetSettingsAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class SavePriceSettingsHandler(IDiscountStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SavePriceSettings, SalesSaved>
{
    public async Task<SalesSaved> Handle(SavePriceSettings request, CancellationToken cancellationToken)
    {
        var before = await store.GetSettingsAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var saved = await store.SaveSettingsAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.SalesSettings", saved.Id, new { Before = before with { RowVersion = [] }, After = request with { RowVersion = [] } });
        return saved;
    }
}
