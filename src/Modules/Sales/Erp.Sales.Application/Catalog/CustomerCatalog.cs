using Erp.Core.Contracts;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Catalog;

/// <summary>Un rand din catalogul clientului (V1 3.6); CompanyId gol = valabil in toate firmele grupului.</summary>
public sealed record CustomerItemDto(int Id, int? CompanyId, int PartnerId, string PartnerName, int ItemVariantId, string VariantCode, string VariantName,
    string? CustomerCode, string? CustomerName, int OrderUomId, string OrderUomCode, decimal? OrderMultiple, bool IsListed, DateOnly? ListedFrom,
    DateOnly? ListedTo, CustomerItemSource Source, bool IsActive, byte[] RowVersion);

/// <summary>Rezultatul invatarii: randul de catalog si daca s-a creat sau completat ceva.</summary>
public sealed record CustomerItemLearned(int Id, bool Changed);

public interface ICustomerCatalogStore
{
    Task<IReadOnlyList<CustomerItemDto>> ListAsync(int companyId, int? partnerId, int? itemVariantId, bool onlyListed, CancellationToken ct);

    Task<SalesSaved> SaveAsync(int companyId, SaveCustomerItem item, string? nameSearch, int userId, CancellationToken ct);

    Task<CustomerItemLearned> LearnAsync(int companyId, LearnCustomerItem item, string? nameSearch, int userId, CancellationToken ct);

    Task<CustomerMatchData> LoadMatchDataAsync(int companyId, int partnerId, IReadOnlyCollection<string> codes, CancellationToken ct);
}

/// <summary>Catalogul clientului vazut din firma curenta, dupa client sau dupa varianta.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CustomerTermsView)]
public sealed record GetCustomerItems(int? PartnerId = null, int? ItemVariantId = null, bool OnlyListed = false) : IQuery<IReadOnlyList<CustomerItemDto>>;

/// <summary>Salveaza un rand din catalogul clientului (manual sau din import); un rand folosit nu se sterge, se dezactiveaza.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CustomerItemManage)]
[Audited("Sales.CustomerItem.Save")]
public sealed record SaveCustomerItem(int? Id, bool AllCompanies, int PartnerId, int ItemVariantId, string? CustomerCode, string? CustomerName, int OrderUomId,
    decimal? OrderMultiple, bool IsListed, DateOnly? ListedFrom, DateOnly? ListedTo, bool IsActive, byte[]? RowVersion,
    CustomerItemSource Source = CustomerItemSource.Manual) : ICommand<SalesSaved>;

/// <summary>Confirmarea manuala a unei potriviri (V1 4.4): creeaza sau completeaza randul de catalog, ca data viitoare potrivirea sa fie sigura.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CustomerItemManage)]
[Audited("Sales.CustomerItem.Learn")]
public sealed record LearnCustomerItem(int PartnerId, string? CustomerCode, string? CustomerName, int ItemVariantId, int UomId) : ICommand<CustomerItemLearned>;

/// <summary>Potrivirea liniilor primite de la client cu variantele noastre (V1 4.4), fara a scrie nimic; o folosesc importul comenzilor si ecranul.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CustomerTermsView)]
public sealed record MatchCustomerLines(int PartnerId, IReadOnlyList<CustomerIncomingLine> Lines) : IQuery<IReadOnlyList<CustomerMatchResult>>;

internal sealed class SaveCustomerItemValidator : AbstractValidator<SaveCustomerItem>
{
    public SaveCustomerItemValidator()
    {
        RuleFor(x => x.PartnerId).GreaterThan(0).WithMessage("Alegeți clientul.");
        RuleFor(x => x.ItemVariantId).GreaterThan(0).WithMessage("Alegeți varianta.");
        RuleFor(x => x.OrderUomId).GreaterThan(0).WithMessage("Alegeți unitatea de măsură a comenzii.");
        RuleFor(x => x).Must(x => !string.IsNullOrWhiteSpace(x.CustomerCode) || !string.IsNullOrWhiteSpace(x.CustomerName) || x.IsListed)
            .WithName("CustomerCode").WithMessage("Completați codul sau denumirea de la client, sau listați articolul.");
        RuleFor(x => x.CustomerCode).MaximumLength(60);
        RuleFor(x => x.CustomerName).MaximumLength(300);
        RuleFor(x => x.OrderMultiple).GreaterThan(0m).When(x => x.OrderMultiple is not null).WithMessage("Multiplul de comandă este pozitiv.");
        RuleFor(x => x.ListedTo).GreaterThanOrEqualTo(x => x.ListedFrom).When(x => x.ListedTo is not null && x.ListedFrom is not null)
            .WithMessage("Sfârșitul listării este după început.");
        RuleFor(x => x.Source).IsInEnum();
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class LearnCustomerItemValidator : AbstractValidator<LearnCustomerItem>
{
    public LearnCustomerItemValidator()
    {
        RuleFor(x => x).Must(x => !string.IsNullOrWhiteSpace(x.CustomerCode) || !string.IsNullOrWhiteSpace(x.CustomerName))
            .WithName("CustomerCode").WithMessage("Linia nu are nici cod, nici denumire de la client.");
        RuleFor(x => x.ItemVariantId).GreaterThan(0).WithMessage("Alegeți varianta.");
        RuleFor(x => x.UomId).GreaterThan(0).WithMessage("Alegeți unitatea de măsură.");
    }
}

internal sealed class MatchCustomerLinesValidator : AbstractValidator<MatchCustomerLines>
{
    public MatchCustomerLinesValidator()
    {
        RuleFor(x => x.Lines).NotEmpty().Must(l => l.Count <= 2000).WithMessage("Trimiteți între 1 și 2.000 de linii.");
    }
}

internal sealed class GetCustomerItemsHandler(ICustomerCatalogStore store, ICurrentContext context) : IQueryHandler<GetCustomerItems, IReadOnlyList<CustomerItemDto>>
{
    public Task<IReadOnlyList<CustomerItemDto>> Handle(GetCustomerItems request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.PartnerId, request.ItemVariantId, request.OnlyListed, cancellationToken);
}

internal sealed class SaveCustomerItemHandler(ICustomerCatalogStore store, ICurrentContext context, IAuditScope audit, IOutbox outbox)
    : ICommandHandler<SaveCustomerItem, SalesSaved>
{
    public async Task<SalesSaved> Handle(SaveCustomerItem request, CancellationToken cancellationToken)
    {
        var item = request with
        {
            CustomerCode = string.IsNullOrWhiteSpace(request.CustomerCode) ? null : request.CustomerCode.Trim(),
            CustomerName = string.IsNullOrWhiteSpace(request.CustomerName) ? null : request.CustomerName.Trim(),
        };
        var nameSearch = CustomerMatcher.Normalize(item.CustomerName);
        var saved = await store.SaveAsync(context.CompanyId, item, nameSearch.Length == 0 ? null : nameSearch, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Sales.CustomerItem", saved.Id, item with { RowVersion = null });
        await outbox.EnqueueAsync(new CatalogClientModificat(item.PartnerId, item.ItemVariantId, item.CustomerCode, item.OrderUomId, item.IsListed, item.IsActive)
            { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        return saved;
    }
}

internal sealed class LearnCustomerItemHandler(ICustomerCatalogStore store, ICurrentContext context, IAuditScope audit, IOutbox outbox)
    : ICommandHandler<LearnCustomerItem, CustomerItemLearned>
{
    public async Task<CustomerItemLearned> Handle(LearnCustomerItem request, CancellationToken cancellationToken)
    {
        var item = request with
        {
            CustomerCode = string.IsNullOrWhiteSpace(request.CustomerCode) ? null : request.CustomerCode.Trim(),
            CustomerName = string.IsNullOrWhiteSpace(request.CustomerName) ? null : request.CustomerName.Trim(),
        };
        var nameSearch = CustomerMatcher.Normalize(item.CustomerName);
        var learned = await store.LearnAsync(context.CompanyId, item, nameSearch.Length == 0 ? null : nameSearch, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        if (learned.Changed)
        {
            audit.Describe("Sales.CustomerItem", learned.Id, item);
            await outbox.EnqueueAsync(new CatalogClientModificat(item.PartnerId, item.ItemVariantId, item.CustomerCode, item.UomId, false, true)
                { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        }

        return learned;
    }
}

internal sealed class MatchCustomerLinesHandler(ICustomerCatalogStore store, ICurrentContext context)
    : IQueryHandler<MatchCustomerLines, IReadOnlyList<CustomerMatchResult>>
{
    public async Task<IReadOnlyList<CustomerMatchResult>> Handle(MatchCustomerLines request, CancellationToken cancellationToken)
    {
        var codes = request.Lines.SelectMany(l => new[] { l.OurCode, l.Gtin }).Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var data = await store.LoadMatchDataAsync(context.CompanyId, request.PartnerId, codes, cancellationToken).ConfigureAwait(false);
        return request.Lines.Select(l => CustomerMatcher.Match(l, data)).ToList();
    }
}
