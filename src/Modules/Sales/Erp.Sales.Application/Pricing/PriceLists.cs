using Erp.Core.Contracts;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Pricing;

public sealed record PriceRoundingRuleDto(int Id, string Code, string Name, decimal Step, decimal? Ending, RoundingDirection Direction, bool IsSystem,
    bool IsActive, bool IsUsed, byte[] RowVersion);

/// <summary>O lista de preturi (V2 3.1) cu folosirea ei: liniile in vigoare azi, clientii, grupele si listele copil.</summary>
public sealed record PriceListDto(int Id, string Code, string Name, PriceListKind Kind, string CurrencyCode, bool PricesIncludeVat, int? ParentPriceListId,
    string? ParentCode, decimal ParentAdjustPct, int? RoundingRuleId, string? RoundingCode, int? PrecisionPolicyId, bool RequiresApproval, DateOnly ValidFrom,
    DateOnly? ValidTo, int? PartnerId, string? PartnerName, bool IsDefault, bool IsActive, string? Notes, int LineCount, int CustomerCount, int GroupCount,
    int ChildCount, bool IsUsed, byte[] RowVersion);

/// <summary>O linie de lista, cu istoricul ei: cine a creat-o, din ce modificare vine, motivul si daca e in vigoare azi.</summary>
public sealed record SalesPriceListLineDto(long Id, int PriceListId, string PriceListCode, int? ItemVariantId, string? VariantCode, string? VariantName, int ItemId,
    string ItemCode, string ItemName, PriceTargetKind TargetKind, decimal MinQty, decimal Price, decimal? MinPrice, DateOnly ValidFrom, DateOnly? ValidTo,
    bool IsTemporary, int? PriceChangeId, string? PriceChangeNumber, int? ReasonCodeId, string? ReasonCode, string? Notes, DateTime CreatedAt,
    string? CreatedByName, bool IsInEffect, byte[] RowVersion);

/// <summary>Ce linii arata lista: 1 in vigoare azi · 2 in vigoare si viitoare · 3 tot istoricul.</summary>
public enum PriceLineView : byte
{
    Today = 1,
    CurrentAndFuture = 2,
    History = 3,
}

/// <summary>Pretul unei variante pentru un client sau o lista, pas cu pas (macheta v2-06).</summary>
public sealed record PriceQuote(int? PriceListId, PricedLineDto? Line, IReadOnlyList<PriceChainLevel> Chain);

/// <summary>Accesul la date pentru listele de preturi (sales.usp_PriceRoundingRule_*, usp_PriceList_*, usp_PriceListLine_*).</summary>
public interface IPriceListStore
{
    Task<IReadOnlyList<PriceRoundingRuleDto>> ListRoundingRulesAsync(CancellationToken ct);

    Task<SalesSaved> SaveRoundingRuleAsync(SavePriceRoundingRule rule, int userId, CancellationToken ct);

    Task<IReadOnlyList<PriceListDto>> ListAsync(int companyId, int? id, int? partnerId, DateOnly today, CancellationToken ct);

    Task<SalesSaved> SaveAsync(int companyId, SavePriceList list, int userId, CancellationToken ct);

    Task<SalesSaved> AssignAsync(int companyId, AssignPriceList assignment, int userId, CancellationToken ct);

    Task<IReadOnlyList<SalesPriceListLineDto>> ListLinesAsync(int companyId, GetPriceListLines query, DateOnly today, CancellationToken ct);

    Task<SavedPriceLine> SaveLineAsync(int companyId, SavePriceListLine line, bool delete, DateOnly today, int userId, CancellationToken ct);
}

/// <summary>Linia salvata, cu tinta si pretul ei (pentru evenimentul PreturiVanzareModificate).</summary>
public sealed record SavedPriceLine(long Id, byte[] RowVersion, int? ItemVariantId, int? ItemId, decimal MinQty, decimal Price, DateOnly ValidFrom,
    DateOnly? ValidTo, bool IsTemporary, PriceListKind Kind);

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.PriceListView)]
public sealed record GetPriceRoundingRules : IQuery<IReadOnlyList<PriceRoundingRuleDto>>;

/// <summary>O regula de rotunjire (V2 3.2), nomenclator al instalarii.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.PriceListManage)]
[Audited("Sales.PriceRoundingRule.Save")]
public sealed record SavePriceRoundingRule(int? Id, string Code, string Name, decimal Step, decimal? Ending, RoundingDirection Direction, bool IsActive,
    byte[]? RowVersion = null) : ICommand<SalesSaved>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.PriceListView)]
public sealed record GetPriceLists(int? PartnerId = null) : IQuery<IReadOnlyList<PriceListDto>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.PriceListView)]
public sealed record GetPriceList(int Id) : IQuery<PriceListDto>;

/// <summary>Salveaza o lista de preturi a firmei curente (V2 3.1); PartnerId completat = lista proprie a clientului (3.1.1).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.PriceListManage)]
[Audited("Sales.PriceList.Save")]
public sealed record SavePriceList(int? Id, string Code, string Name, PriceListKind Kind, string CurrencyCode, bool PricesIncludeVat, int? ParentPriceListId,
    decimal ParentAdjustPct, int? RoundingRuleId, int? PrecisionPolicyId, bool RequiresApproval, DateOnly ValidFrom, DateOnly? ValidTo, int? PartnerId,
    bool IsDefault, bool IsActive, string? Notes, byte[]? RowVersion = null) : ICommand<SalesSaved>;

/// <summary>Lista unui client (in conditiile lui) sau a unei grupe comerciale (regula 1); PriceListId gol scoate lista.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.PriceListManage)]
[Audited("Sales.PriceList.Assign")]
public sealed record AssignPriceList(int? PartnerId, int? CustomerGroupId, int? PriceListId) : ICommand<SalesSaved>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.PriceListView)]
public sealed record GetPriceListLines(int? PriceListId, int? ItemVariantId = null, int? ItemId = null, string? Search = null,
    PriceLineView View = PriceLineView.CurrentAndFuture) : IQuery<IReadOnlyList<SalesPriceListLineDto>>;

/// <summary>
/// O linie scrisa direct (V2 3.1, regula 4), doar pe o lista fara aprobare; linia in vigoare nu se modifica (52105). La modificare (Id completat) raman
/// tinta, pragul si felul liniei; se schimba pretul, perioada, motivul si nota.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.PriceListManage)]
[Audited("Sales.PriceListLine.Save")]
public sealed record SavePriceListLine(long? Id, int PriceListId, int? ItemVariantId, int? ItemId, decimal MinQty, decimal Price, decimal? MinPrice,
    DateOnly ValidFrom, DateOnly? ValidTo, bool IsTemporary, int? ReasonCodeId, string? Notes, byte[]? RowVersion = null) : ICommand<SalesLineSaved>;

/// <summary>Sterge o linie viitoare a unei liste fara aprobare (liniile in vigoare raman in istoric, 52105).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.PriceListManage)]
[Audited("Sales.PriceListLine.Delete")]
public sealed record DeletePriceListLine(int PriceListId, long Id, byte[] RowVersion) : ICommand<SalesLineSaved>;

/// <summary>Pretul unei variante pas cu pas (v2-06): pentru un client (lista lui) sau pentru o lista data, la o data, intr-o moneda.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.PriceListView)]
public sealed record GetPriceQuote(int? PartnerId, int? PriceListId, int ItemVariantId, int? UomId, decimal Qty, DateOnly? Date, string? CurrencyCode)
    : IQuery<PriceQuote>;

internal sealed class SavePriceRoundingRuleValidator : AbstractValidator<SavePriceRoundingRule>
{
    public SavePriceRoundingRuleValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(20).WithMessage("Codul are între 1 și 20 de caractere.");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100).WithMessage("Denumirea are între 1 și 100 de caractere.");
        RuleFor(x => x.Step).GreaterThan(0m).WithMessage("Pasul este pozitiv.");
        RuleFor(x => x.Direction).IsInEnum().WithMessage("Alegeți sensul rotunjirii.");
        RuleFor(x => x.Ending).Must((r, e) => e is null || (e >= 0m && e < r.Step && r.Direction != RoundingDirection.Nearest))
            .WithMessage("Terminația e mai mică decât pasul și cere sensul în sus sau în jos.");
    }
}

internal sealed class SavePriceListValidator : AbstractValidator<SavePriceList>
{
    public SavePriceListValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(20).WithMessage("Codul are între 1 și 20 de caractere.");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100).WithMessage("Denumirea are între 1 și 100 de caractere.");
        RuleFor(x => x.Kind).IsInEnum().WithMessage("Alegeți felul listei.");
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3).WithMessage("Alegeți moneda listei.");
        RuleFor(x => x.ParentAdjustPct).InclusiveBetween(-90m, 500m).WithMessage("Ajustarea față de părinte este între −90 și +500 %.");
        RuleFor(x => x.ParentAdjustPct).Equal(0m).When(x => x.ParentPriceListId is null).WithMessage("Ajustarea se dă doar față de o listă părinte.");
        RuleFor(x => x.ValidTo).Must((l, to) => to is null || to >= l.ValidFrom).WithMessage("Sfârșitul perioadei e după început.");
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

internal sealed class AssignPriceListValidator : AbstractValidator<AssignPriceList>
{
    public AssignPriceListValidator() =>
        RuleFor(x => x).Must(a => (a.PartnerId is null) != (a.CustomerGroupId is null)).WithMessage("Lista se atribuie unui client sau unei grupe.");
}

internal sealed class SavePriceListLineValidator : AbstractValidator<SavePriceListLine>
{
    public SavePriceListLineValidator()
    {
        RuleFor(x => x).Must(l => l.Id is not null || ((l.ItemVariantId is null) != (l.ItemId is null)))
            .WithMessage("Linia are exact o țintă: o variantă sau un model.");
        RuleFor(x => x.MinQty).GreaterThanOrEqualTo(0m).WithMessage("Pragul de cantitate nu e negativ.");
        RuleFor(x => x.Price).GreaterThanOrEqualTo(0m).WithMessage("Prețul nu e negativ.");
        RuleFor(x => x.MinPrice).GreaterThanOrEqualTo(0m).When(x => x.MinPrice is not null).WithMessage("Prețul minim nu e negativ.");
        RuleFor(x => x.ValidTo).NotNull().When(x => x.IsTemporary).WithMessage("Linia temporară are o dată de sfârșit.");
        RuleFor(x => x.ValidTo).Must((l, to) => to is null || to >= l.ValidFrom).WithMessage("Sfârșitul e după început.");
        RuleFor(x => x.Notes).MaximumLength(300);
    }
}

internal sealed class GetPriceQuoteValidator : AbstractValidator<GetPriceQuote>
{
    public GetPriceQuoteValidator()
    {
        RuleFor(x => x).Must(q => q.PartnerId is not null || q.PriceListId is not null).WithMessage("Alegeți un client sau o listă de prețuri.");
        RuleFor(x => x.Qty).GreaterThanOrEqualTo(0m).WithMessage("Cantitatea nu e negativă.");
        // Vine din adresă, deci nu trece prin limita comună a zecimalelor din corpul cererii (DecimalText).
        RuleFor(x => x.Qty).Must(PreviewLimits.Fits).WithMessage("Cantitatea este prea mare.");
    }
}

internal sealed class GetPriceRoundingRulesHandler(IPriceListStore store) : IQueryHandler<GetPriceRoundingRules, IReadOnlyList<PriceRoundingRuleDto>>
{
    public Task<IReadOnlyList<PriceRoundingRuleDto>> Handle(GetPriceRoundingRules request, CancellationToken cancellationToken) =>
        store.ListRoundingRulesAsync(cancellationToken);
}

internal sealed class SavePriceRoundingRuleHandler(IPriceListStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SavePriceRoundingRule, SalesSaved>
{
    public async Task<SalesSaved> Handle(SavePriceRoundingRule request, CancellationToken cancellationToken)
    {
        var saved = await store.SaveRoundingRuleAsync(request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.PriceRoundingRule", saved.Id, request with { RowVersion = null });
        return saved;
    }
}

internal sealed class GetPriceListsHandler(IPriceListStore store, ICurrentContext context, TimeProvider time) : IQueryHandler<GetPriceLists, IReadOnlyList<PriceListDto>>
{
    public Task<IReadOnlyList<PriceListDto>> Handle(GetPriceLists request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, null, request.PartnerId, SalesDays.Today(time), cancellationToken);
}

internal sealed class GetPriceListHandler(IPriceListStore store, ICurrentContext context, TimeProvider time) : IQueryHandler<GetPriceList, PriceListDto>
{
    public async Task<PriceListDto> Handle(GetPriceList request, CancellationToken cancellationToken) =>
        (await store.ListAsync(context.CompanyId, request.Id, null, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)).SingleOrDefault()
        ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Lista de prețuri nu există în firmă.");
}

internal sealed class SavePriceListHandler(IPriceListStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SavePriceList, SalesSaved>
{
    public async Task<SalesSaved> Handle(SavePriceList request, CancellationToken cancellationToken)
    {
        var saved = await store.SaveAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.PriceList", saved.Id, request with { RowVersion = null });
        return saved;
    }
}

internal sealed class AssignPriceListHandler(IPriceListStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<AssignPriceList, SalesSaved>
{
    public async Task<SalesSaved> Handle(AssignPriceList request, CancellationToken cancellationToken)
    {
        var saved = await store.AssignAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe(request.PartnerId is null ? "Sales.CustomerGroup" : "Sales.CustomerTerms", saved.Id, request);
        return saved;
    }
}

internal sealed class GetPriceListLinesHandler(IPriceListStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetPriceListLines, IReadOnlyList<SalesPriceListLineDto>>
{
    public Task<IReadOnlyList<SalesPriceListLineDto>> Handle(GetPriceListLines request, CancellationToken cancellationToken) =>
        store.ListLinesAsync(context.CompanyId, request, SalesDays.Today(time), cancellationToken);
}

internal sealed class SavePriceListLineHandler(IPriceListStore store, ICurrentContext context, IAuditScope audit, IOutbox outbox, TimeProvider time)
    : ICommandHandler<SavePriceListLine, SalesLineSaved>
{
    public async Task<SalesLineSaved> Handle(SavePriceListLine request, CancellationToken cancellationToken)
    {
        var saved = await store.SaveLineAsync(context.CompanyId, request, false, SalesDays.Today(time), context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.PriceListLine", saved.Id, request with { RowVersion = null });

        // Pretul nou (de azi sau programat) pleaca spre POS, e-commerce si Stocuri (V2 5.1); tinta si pragul sunt cele ale liniei salvate.
        await outbox.EnqueueAsync(new PreturiVanzareModificate(request.PriceListId, saved.Kind, saved.ValidFrom,
            [new PriceChangedItem(saved.ItemVariantId, saved.ItemId, saved.MinQty, saved.Price, saved.IsTemporary ? saved.ValidTo : null)])
            { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        return new SalesLineSaved(saved.Id, saved.RowVersion);
    }
}

internal sealed class DeletePriceListLineHandler(IPriceListStore store, ICurrentContext context, IAuditScope audit, TimeProvider time)
    : ICommandHandler<DeletePriceListLine, SalesLineSaved>
{
    public async Task<SalesLineSaved> Handle(DeletePriceListLine request, CancellationToken cancellationToken)
    {
        var line = new SavePriceListLine(request.Id, request.PriceListId, null, null, 0m, 0m, null, default, null, false, null, null, request.RowVersion);
        var saved = await store.SaveLineAsync(context.CompanyId, line, true, SalesDays.Today(time), context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.PriceListLine", request.Id, new { request.PriceListId, request.Id, saved.ItemVariantId, saved.ItemId, saved.MinQty, Deleted = true });
        return new SalesLineSaved(saved.Id, saved.RowVersion);
    }
}

internal sealed class GetPriceQuoteHandler(PriceEngine engine, ICurrentContext context, TimeProvider time) : IQueryHandler<GetPriceQuote, PriceQuote>
{
    public async Task<PriceQuote> Handle(GetPriceQuote request, CancellationToken cancellationToken)
    {
        var currency = string.IsNullOrWhiteSpace(request.CurrencyCode) ? "RON" : request.CurrencyCode.Trim().ToUpperInvariant();
        var listId = request.PriceListId
            ?? await engine.ResolvePriceListAsync(context.CompanyId, request.PartnerId!.Value, currency, cancellationToken).ConfigureAwait(false);
        if (listId is not { } id)
        {
            return new PriceQuote(null, null, []);
        }

        var (result, chain) = await engine.PriceDetailedAsync(new PriceRequest(context.CompanyId, request.PartnerId ?? 0, null, SalesDocumentType.SalesOrder, 0, id,
            request.Date ?? SalesDays.Today(time), currency, null, null, context.UserId, null, [],
            [new PriceRequestLine(1, request.ItemVariantId, request.UomId, request.Qty, null, null, null, null, [])]), cancellationToken).ConfigureAwait(false);
        return new PriceQuote(id, result.Lines[0], chain);
    }
}
