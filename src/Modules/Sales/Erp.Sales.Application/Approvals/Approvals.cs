using Erp.Core.Contracts;
using Erp.Sales.Application.Orders;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Approvals;

// Vanzari V3.3 (02.03, V3 3.8; V2 3.9): aprobarea pe valoare a ofertelor si comenzilor, pe niveluri si roluri, cu jurnalul doar prin adaugare.

/// <summary>Aprobarea ceruta unui document: nivelul (1–3) si zilele de plata peste conditiile clientului, scrise in jurnal.</summary>
public sealed record ApprovalNeed(byte Level, short ExtraDays);

/// <summary>Planul aprobarii pentru utilizatorul curent: nivelul cerut (null = fara aprobare), nivelul lui de aprobator si setarile firmei.</summary>
public sealed record ApprovalPlan(byte? RequiredLevel, byte? ApproverLevel, bool OrderValueApproval, decimal ReapprovalTolerancePct,
    byte? PriceApproverLevel = null);

public enum ApprovalAction : byte
{
    Requested = 1,
    Approved = 2,
    Rejected = 3,
}

public sealed record ApprovalEntryDto(long Id, short Revision, byte RequiredLevel, ApprovalAction Action, decimal NetAmountRon, short ExtraDays, string? Comment,
    int ActorId, string ActorName, DateTime At);

/// <summary>Starea documentului dupa decizie (oferta sau comanda).</summary>
public sealed record ApprovalDecisionState(long Id, string? Number, byte Status, short Revision, byte[] RowVersion);

public sealed record SalesApprovalRuleDto(int Id, byte Kind, byte AppliesTo, byte Level, int RoleId, string RoleCode, string RoleName, decimal? MaxNetAmountRon,
    short? MaxExtraPaymentDays, decimal? MaxManualDiscountPct, decimal? MaxTotalDiscountPct, decimal? MinMarginPct, bool? AllowBelowCost, bool IsActive,
    byte[] RowVersion);

/// <summary>Accesul la date al aprobarilor (sales.usp_SalesApproval_*, sales.usp_SalesApprovalRule_*).</summary>
public interface ISalesApprovalStore
{
    Task<ApprovalPlan> PlanAsync(int companyId, int userId, SalesDocumentType documentType, decimal netAmountRon, short extraDays, CancellationToken ct);

    Task RequestAsync(int companyId, SalesDocumentType documentType, long id, ApprovalNeed need, int userId, CancellationToken ct);

    Task<ApprovalDecisionState> DecideAsync(int companyId, DecideSalesApproval decision, int userId, CancellationToken ct);

    Task<IReadOnlyList<ApprovalEntryDto>> HistoryAsync(int companyId, SalesDocumentType documentType, long id, CancellationToken ct);

    Task<IReadOnlyList<SalesApprovalRuleDto>> ListRulesAsync(int companyId, byte? kind, CancellationToken ct);

    Task<SalesSaved> SaveRuleAsync(int companyId, SaveSalesApprovalRule rule, int userId, CancellationToken ct);

    Task<ApprovalAuthorLimit> AuthorLimitAsync(int companyId, int userId, SalesDocumentType documentType, CancellationToken ct);
}

/// <summary>Plafonul autorului din regulile rolurilor lui (null = fara limita; HasRule false = nicio regula, deci orice document cere aprobare).</summary>
public sealed record ApprovalAuthorLimit(bool HasRule, decimal? MaxNetAmountRon, short? MaxExtraPaymentDays, bool IsAdmin);

/// <summary>
/// Contextul aprobarii pe valoare (macheta v3-11): valoarea principala si cea maxima (oferta) in lei, termenul documentului fata de conditiile clientului,
/// cine a cerut aprobarea si plafonul lui, motivele depasirii si rolurile care pot aproba la nivelul cerut.
/// </summary>
public sealed record SalesApprovalContextDto(byte? RequiredLevel, decimal NetAmountRon, decimal? MaxNetAmountRon, short PaymentTermDays, short TermsPaymentDays,
    short ExtraDays, int? RequestedBy, string? RequestedByName, DateTime? RequestedAt, bool AuthorHasRule, decimal? AuthorMaxNetAmountRon,
    short? AuthorMaxExtraPaymentDays, bool ValueExceeded, bool TermExceeded, IReadOnlyList<SalesApproverRoleDto> ApproverRoles);

public sealed record SalesApproverRoleDto(string RoleCode, string RoleName, byte Level);

/// <summary>Contextul aprobarii unui document; dreptul de consultare este al documentului (Sales.Quote.View sau Sales.Order.View).</summary>
[Module(SalesModule.Code)]
[AuthenticatedUser]
public sealed record GetSalesApprovalContext(SalesDocumentType DocumentType, long Id) : IQuery<SalesApprovalContextDto>;

/// <summary>
/// Planul aprobarii pe valoare (V3 3.8): valoarea neta in lei (la oferta, cea maxima) si zilele de plata peste termenul efectiv al clientului (V1).
/// Rezultatul null inseamna ca autorul isi acopera documentul din regulile lui (sau firma n-are reguli).
/// </summary>
public sealed class ApprovalPlanner(ISalesApprovalStore store, ICustomerTermsProvider terms, ICurrentContext context)
{
    public async Task<(ApprovalNeed? Need, ApprovalPlan Plan)> PlanAsync(SalesDocumentType documentType, int partnerId, short paymentTermDays, decimal netAmountRon,
        CancellationToken ct)
    {
        var effective = await terms.GetEffectiveAsync(context.CompanyId, partnerId, ct).ConfigureAwait(false);
        var extra = (short)Math.Max(0, paymentTermDays - effective.PaymentTermDays);
        var plan = await store.PlanAsync(context.CompanyId, context.UserId, documentType, netAmountRon, extra, ct).ConfigureAwait(false);
        return (plan.RequiredLevel is { } level ? new ApprovalNeed(level, extra) : null, plan);
    }

    /// <summary>Revizia cere aprobare doar peste valoarea aprobata plus toleranta (ReapprovalTolerancePct) si doar daca autorul nu si-o acopera.</summary>
    public static bool OverTolerance(decimal newAmountRon, decimal? approvedAmountRon, decimal tolerancePct) =>
        approvedAmountRon is not { } approved || newAmountRon > Math.Round(approved * (1 + tolerancePct / 100m), 4);
}

/// <summary>
/// Aproba sau respinge o oferta sau o comanda care asteapta aprobarea pe valoare (V3 3.8): aprobatorul are Sales.Approval.Value si o regula de nivel cel
/// putin egal cu cel cerut (52227), dar nu e cel care a cerut aprobarea (52116). Oferta aprobata pleaca la client cu QuoteSendOnApproval; comanda aprobata
/// se confirma (sub aprobator), iar cea confirmata si revizuita isi pierde ApprovalHold. Respinsa: oferta si ciorna comenzii revin in ciorna.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ApprovalValue)]
[Audited("Sales.Approval.Decide")]
public sealed record DecideSalesApproval(SalesDocumentType DocumentType, long Id, bool Approve, string? Comment, byte[] RowVersion) : ICommand<ApprovalDecisionState>;

/// <summary>Jurnalul aprobarilor unui document; dreptul de consultare este al documentului (Sales.Quote.View sau Sales.Order.View).</summary>
[Module(SalesModule.Code)]
[AuthenticatedUser]
public sealed record GetSalesApprovalHistory(SalesDocumentType DocumentType, long Id) : IQuery<IReadOnlyList<ApprovalEntryDto>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.SettingsManage)]
public sealed record GetSalesApprovalRules(byte? Kind) : IQuery<IReadOnlyList<SalesApprovalRuleDto>>;

/// <summary>Regula de aprobare (V2 3.9): tipul (1 pret, 2 valoare, 3 note de credit), documentele, nivelul 0–3, rolul si limitele (goale = fara limita).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.SettingsManage)]
[Audited("Sales.ApprovalRule.Save")]
public sealed record SaveSalesApprovalRule(int? Id, byte Kind, byte AppliesTo, byte Level, int RoleId, decimal? MaxNetAmountRon, short? MaxExtraPaymentDays,
    decimal? MaxManualDiscountPct, decimal? MaxTotalDiscountPct, decimal? MinMarginPct, bool? AllowBelowCost, bool IsActive, byte[]? RowVersion)
    : ICommand<SalesSaved>;

public sealed class DecideSalesApprovalValidator : AbstractValidator<DecideSalesApproval>
{
    public DecideSalesApprovalValidator()
    {
        RuleFor(x => x.DocumentType)
            .Must(t => t is SalesDocumentType.SalesQuote or SalesDocumentType.SalesOrder or SalesDocumentType.SalesProforma or SalesDocumentType.SalesInvoice)
            .WithMessage("Aprobarea este pentru oferte, comenzi și, la excepțiile de preț, pentru proforme și facturi fără sursă.");
        RuleFor(x => x.Comment).MaximumLength(500);
        RuleFor(x => x.Comment).NotEmpty().When(x => !x.Approve).WithMessage("Respingerea cere un motiv.");
        RuleFor(x => x.RowVersion).NotEmpty();
    }
}

public sealed class SaveSalesApprovalRuleValidator : AbstractValidator<SaveSalesApprovalRule>
{
    public SaveSalesApprovalRuleValidator()
    {
        RuleFor(x => x.Kind).InclusiveBetween((byte)1, (byte)3);
        RuleFor(x => x.AppliesTo).InclusiveBetween((byte)1, (byte)3);
        RuleFor(x => x.Level).InclusiveBetween((byte)0, (byte)3);
        RuleFor(x => x.MaxNetAmountRon).GreaterThanOrEqualTo(0).When(x => x.MaxNetAmountRon is not null);
        RuleFor(x => x.MaxExtraPaymentDays).GreaterThanOrEqualTo((short)0).When(x => x.MaxExtraPaymentDays is not null);
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null);
    }
}

internal sealed class GetSalesApprovalHistoryHandler(ISalesApprovalStore store, ICurrentContext context)
    : IQueryHandler<GetSalesApprovalHistory, IReadOnlyList<ApprovalEntryDto>>
{
    public Task<IReadOnlyList<ApprovalEntryDto>> Handle(GetSalesApprovalHistory request, CancellationToken cancellationToken)
    {
        var permission = request.DocumentType == SalesDocumentType.SalesQuote ? SalesPermissions.QuoteView : SalesPermissions.OrderView;
        if (!context.HasPermission(permission))
        {
            throw new ErpException(ErpErrorKind.Forbidden, "CORE_FORBIDDEN", $"Lipsește dreptul {permission}.");
        }

        return store.HistoryAsync(context.CompanyId, request.DocumentType, request.Id, cancellationToken);
    }
}

internal sealed class GetSalesApprovalRulesHandler(ISalesApprovalStore store, ICurrentContext context)
    : IQueryHandler<GetSalesApprovalRules, IReadOnlyList<SalesApprovalRuleDto>>
{
    public Task<IReadOnlyList<SalesApprovalRuleDto>> Handle(GetSalesApprovalRules request, CancellationToken cancellationToken) =>
        store.ListRulesAsync(context.CompanyId, request.Kind, cancellationToken);
}

internal sealed class SaveSalesApprovalRuleHandler(ISalesApprovalStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveSalesApprovalRule, SalesSaved>
{
    public async Task<SalesSaved> Handle(SaveSalesApprovalRule request, CancellationToken cancellationToken)
    {
        var saved = await store.SaveRuleAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.ApprovalRule", saved.Id, new { request.Kind, request.Level, request.RoleId, request.MaxNetAmountRon, request.MaxExtraPaymentDays });
        return saved;
    }
}

internal sealed class GetSalesApprovalContextHandler(ISalesApprovalStore store, IQuoteStore quotes, ISalesOrderStore orders, ICustomerTermsProvider terms,
    ICurrentContext context, TimeProvider time) : IQueryHandler<GetSalesApprovalContext, SalesApprovalContextDto>
{
    public async Task<SalesApprovalContextDto> Handle(GetSalesApprovalContext request, CancellationToken cancellationToken)
    {
        var quote = request.DocumentType == SalesDocumentType.SalesQuote;
        var permission = quote ? SalesPermissions.QuoteView : SalesPermissions.OrderView;
        if (!context.HasPermission(permission))
        {
            throw new ErpException(ErpErrorKind.Forbidden, "CORE_FORBIDDEN", $"Lipsește dreptul {permission}.");
        }

        var today = SalesDays.Today(time);
        int partnerId;
        short paymentTermDays;
        decimal net;
        decimal? max;
        if (quote)
        {
            var q = await quotes.GetAsync(context.CompanyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false)
                ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_QUOTE_NOT_FOUND", "Oferta nu există.");
            (partnerId, paymentTermDays, net, max) = (q.Header.PartnerId, q.Header.PaymentTermDays, q.Header.NetAmountRon, q.Header.MaxNetAmountRon);
        }
        else
        {
            var o = await orders.GetAsync(context.CompanyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false)
                ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_ORDER_NOT_FOUND", "Comanda nu există.");
            (partnerId, paymentTermDays, net, max) = (o.Header.PartnerId, o.Header.PaymentTermDays, o.Header.NetAmountRon, null);
        }

        var effective = await terms.GetEffectiveAsync(context.CompanyId, partnerId, cancellationToken).ConfigureAwait(false);
        var extra = (short)Math.Max(0, paymentTermDays - effective.PaymentTermDays);
        var history = await store.HistoryAsync(context.CompanyId, request.DocumentType, request.Id, cancellationToken).ConfigureAwait(false);
        var requested = history.Where(h => h.Action == ApprovalAction.Requested).MaxBy(h => h.Id);
        var level = requested?.RequiredLevel;
        var author = requested is null ? null
            : await store.AuthorLimitAsync(context.CompanyId, requested.ActorId, request.DocumentType, cancellationToken).ConfigureAwait(false);
        var amount = max ?? net;
        var valueExceeded = author is { IsAdmin: false } && (!author.HasRule || author.MaxNetAmountRon is { } limit && amount > limit);
        var termExceeded = author is { IsAdmin: false, HasRule: true } && author.MaxExtraPaymentDays is { } days && extra > days;
        var rules = await store.ListRulesAsync(context.CompanyId, 2, cancellationToken).ConfigureAwait(false);
        var docType = (byte)request.DocumentType;
        IReadOnlyList<SalesApproverRoleDto> approvers = level is null ? [] : rules.Where(r => r.IsActive && r.Level >= level && (r.AppliesTo == docType || r.AppliesTo == 3))
            .OrderBy(r => r.Level).ThenBy(r => r.RoleName).Select(r => new SalesApproverRoleDto(r.RoleCode, r.RoleName, r.Level)).Distinct().ToList();
        return new SalesApprovalContextDto(level, net, max, paymentTermDays, effective.PaymentTermDays, extra, requested?.ActorId, requested?.ActorName, requested?.At,
            author?.HasRule ?? false, author?.MaxNetAmountRon, author?.MaxExtraPaymentDays, valueExceeded, termExceeded, approvers);
    }
}
