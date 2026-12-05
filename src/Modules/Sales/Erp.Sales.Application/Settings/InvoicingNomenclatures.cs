using Erp.Core.Contracts;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Settings;

// Vanzari V5.5 (02.03, V5 3.7, 3.8; macheta v5-09): regulile e-Factura pe data (EInvoiceScopeRule) si sabloanele de scadente in transe.

/// <summary>Regula e-Factura vazuta de firma. PartnerScope: 1 PJ din Romania · 2 PF din Romania · 3 UE · 4 din afara UE; Mode: 0 nu · 1 da · 2 dupa setare.</summary>
public sealed record EInvoiceScopeRuleDto(int Id, string Code, string Name, byte PartnerScope, byte Mode, DateOnly ValidFrom, DateOnly? ValidTo, string? LegalBasis,
    bool IsActive, bool IsSystem, byte[] RowVersion);

public sealed record PaymentScheduleLineDto(decimal Pct, short DaysAfter);

/// <summary>Sablonul de scadente: cele livrate (IsSystem) doar se citesc; CustomerCount = clientii firmei care il folosesc in conditii.</summary>
public sealed record PaymentScheduleTemplateDto(int Id, string Code, string Name, bool IsActive, bool IsSystem, int CustomerCount,
    IReadOnlyList<PaymentScheduleLineDto> Lines, byte[] RowVersion);

public interface IInvoicingNomenclatureStore
{
    Task<IReadOnlyList<EInvoiceScopeRuleDto>> ListRulesAsync(int companyId, CancellationToken ct);

    Task<SalesSaved> SaveRuleAsync(int companyId, SaveEInvoiceScopeRule rule, int userId, CancellationToken ct);

    Task<IReadOnlyList<PaymentScheduleTemplateDto>> ListTemplatesAsync(int companyId, CancellationToken ct);

    Task<SalesSaved> SaveTemplateAsync(int companyId, SavePaymentScheduleTemplate template, int userId, CancellationToken ct);
}

[Module(SalesModule.Code)]
[AuthenticatedUser]
public sealed record GetEInvoiceScopeRules : IQuery<IReadOnlyList<EInvoiceScopeRuleDto>>;

/// <summary>Regula e-Factura a firmei; la regulile livrate se schimba doar activarea (52563). Cod duplicat: 52562; valori invalide: 52560.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.SettingsManage)]
[Audited("Sales.EInvoiceScopeRule.Save")]
public sealed record SaveEInvoiceScopeRule(int? Id, string Code, string Name, byte PartnerScope, byte Mode, DateOnly ValidFrom, DateOnly? ValidTo,
    string? LegalBasis, bool IsActive, byte[]? RowVersion) : ICommand<SalesSaved>;

[Module(SalesModule.Code)]
[AuthenticatedUser]
public sealed record GetPaymentScheduleTemplates : IQuery<IReadOnlyList<PaymentScheduleTemplateDto>>;

/// <summary>Sablonul de scadente al firmei: transele insumeaza 100 % (52570); cele livrate nu se modifica (52573); cod duplicat: 52572.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.SettingsManage)]
[Audited("Sales.PaymentScheduleTemplate.Save")]
public sealed record SavePaymentScheduleTemplate(int? Id, string Code, string Name, bool IsActive, IReadOnlyList<PaymentScheduleLineDto> Lines, byte[]? RowVersion)
    : ICommand<SalesSaved>;

internal sealed class SaveEInvoiceScopeRuleValidator : AbstractValidator<SaveEInvoiceScopeRule>
{
    public SaveEInvoiceScopeRuleValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(20).WithMessage("Codul regulii are cel mult 20 de caractere.");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150).WithMessage("Denumirea regulii este obligatorie.");
        RuleFor(x => x.PartnerScope).InclusiveBetween((byte)1, (byte)4);
        RuleFor(x => x.Mode).InclusiveBetween((byte)0, (byte)2);
        RuleFor(x => x.LegalBasis).MaximumLength(200);
        RuleFor(x => x.ValidTo).GreaterThanOrEqualTo(x => x.ValidFrom).When(x => x.ValidTo is not null).WithMessage("Sfârșitul valabilității e după început.");
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class SavePaymentScheduleTemplateValidator : AbstractValidator<SavePaymentScheduleTemplate>
{
    public SavePaymentScheduleTemplateValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(20).WithMessage("Codul șablonului are cel mult 20 de caractere.");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100).WithMessage("Denumirea șablonului este obligatorie.");
        RuleFor(x => x.Lines).NotEmpty().Must(l => l.Count <= 12).WithMessage("Șablonul are între 1 și 12 tranșe.");
        RuleForEach(x => x.Lines).Must(l => l.Pct > 0 && l.DaysAfter is >= 0 and <= 730).WithMessage("Tranșa are procent pozitiv și zile între 0 și 730.");
        RuleFor(x => x.Lines).Must(l => l.Sum(x => x.Pct) == 100m).WithMessage("Procentele tranșelor însumează 100 %.")
            .Must(l => l.Select(x => x.DaysAfter).Distinct().Count() == l.Count).WithMessage("Tranșele au zile diferite.");
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class GetEInvoiceScopeRulesHandler(IInvoicingNomenclatureStore store, ICurrentContext context)
    : IQueryHandler<GetEInvoiceScopeRules, IReadOnlyList<EInvoiceScopeRuleDto>>
{
    public Task<IReadOnlyList<EInvoiceScopeRuleDto>> Handle(GetEInvoiceScopeRules request, CancellationToken cancellationToken) =>
        store.ListRulesAsync(context.CompanyId, cancellationToken);
}

internal sealed class SaveEInvoiceScopeRuleHandler(IInvoicingNomenclatureStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveEInvoiceScopeRule, SalesSaved>
{
    public async Task<SalesSaved> Handle(SaveEInvoiceScopeRule request, CancellationToken cancellationToken)
    {
        var saved = await store.SaveRuleAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.EInvoiceScopeRule", saved.Id, request with { RowVersion = null });
        return saved;
    }
}

internal sealed class GetPaymentScheduleTemplatesHandler(IInvoicingNomenclatureStore store, ICurrentContext context)
    : IQueryHandler<GetPaymentScheduleTemplates, IReadOnlyList<PaymentScheduleTemplateDto>>
{
    public Task<IReadOnlyList<PaymentScheduleTemplateDto>> Handle(GetPaymentScheduleTemplates request, CancellationToken cancellationToken) =>
        store.ListTemplatesAsync(context.CompanyId, cancellationToken);
}

internal sealed class SavePaymentScheduleTemplateHandler(IInvoicingNomenclatureStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SavePaymentScheduleTemplate, SalesSaved>
{
    public async Task<SalesSaved> Handle(SavePaymentScheduleTemplate request, CancellationToken cancellationToken)
    {
        var saved = await store.SaveTemplateAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.PaymentScheduleTemplate", saved.Id, request with { RowVersion = null });
        return saved;
    }
}
