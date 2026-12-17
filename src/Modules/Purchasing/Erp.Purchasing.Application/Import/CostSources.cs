using Erp.Core.Contracts;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Import;

// Documentele din care se aleg costurile de import (02.04 A6 4.4, 4.5; R97): cautate pe server, pe pagini, numai cele pe care aplicarea le accepta.

/// <summary>O pagina de documente care se pot alege si cate sunt in total pentru cautarea data.</summary>
public sealed record CostSourcePage<T>(int Total, IReadOnlyList<T> Rows);

public sealed record CostSourceInvoice(long Id, string? Number, string SupplierDocNo, string PartnerName, DateOnly DocumentDate);

public sealed record CostSourceDeclaration(long Id, string? Number, string Mrn, string PartnerName, DateOnly DeclarationDate);

public sealed record CostSourceReceipt(long Id, string? Number, string PartnerName, DateOnly ReceiptDate, string? SupplierDocNo, decimal NetAmountRon);

/// <summary>Textul cautat (cu caracterele speciale ale lui LIKE marcate literal) si pagina.</summary>
public sealed record CostSourceSearch(string? Text, int Skip, int Take);

public interface ICostSourceReader
{
    Task<CostSourcePage<CostSourceInvoice>> InvoicesAsync(int companyId, CostSourceSearch search, CancellationToken ct);

    Task<CostSourcePage<CostSourceDeclaration>> DeclarationsAsync(int companyId, CostSourceSearch search, CancellationToken ct);

    /// <summary>Gestiunile cu NIR-uri validate ale firmei, pentru restrangerea pe gestiunile utilizatorului.</summary>
    Task<IReadOnlyList<int>> ReceiptWarehousesAsync(int companyId, CancellationToken ct);

    Task<CostSourcePage<CostSourceReceipt>> ReceiptsAsync(int companyId, IReadOnlyCollection<int> warehouseIds, CostSourceSearch search, CancellationToken ct);
}

/// <summary>Cererea unei pagini de documente de ales.</summary>
public interface ICostSourceQuery
{
    string? Search { get; }

    int Skip { get; }

    int Take { get; }
}

/// <summary>Facturile validate cu linii de cost de achizitie.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceView)]
public sealed record SearchCostInvoices(string? Search = null, int Skip = 0, int Take = CostSources.DefaultTake)
    : IQuery<CostSourcePage<CostSourceInvoice>>, ICostSourceQuery;

/// <summary>DVI-urile validate, fara cele de stornare.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.CustomsView)]
public sealed record SearchCostDeclarations(string? Search = null, int Skip = 0, int Take = CostSources.DefaultTake)
    : IQuery<CostSourcePage<CostSourceDeclaration>>, ICostSourceQuery;

/// <summary>NIR-urile validate si nestornate din gestiunile utilizatorului, pe care se poate repartiza un cost.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptView)]
public sealed record SearchCostReceipts(string? Search = null, int Skip = 0, int Take = CostSources.DefaultTake)
    : IQuery<CostSourcePage<CostSourceReceipt>>, ICostSourceQuery;

internal static class CostSources
{
    public const int DefaultTake = 50;
    public const int MaxTake = 100;

    // Textul cautat ajunge intr-un LIKE: caracterele speciale se cauta literal.
    public static CostSourceSearch Of(ICostSourceQuery query) => new(
        string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim().Replace("[", "[[]", StringComparison.Ordinal)
            .Replace("%", "[%]", StringComparison.Ordinal).Replace("_", "[_]", StringComparison.Ordinal),
        query.Skip, query.Take);
}

internal abstract class CostSourceValidator<T> : AbstractValidator<T>
    where T : ICostSourceQuery
{
    protected CostSourceValidator()
    {
        RuleFor(x => x.Search).MaximumLength(100);
        RuleFor(x => x.Skip).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Take).InclusiveBetween(1, CostSources.MaxTake);
    }
}

internal sealed class SearchCostInvoicesValidator : CostSourceValidator<SearchCostInvoices>;

internal sealed class SearchCostDeclarationsValidator : CostSourceValidator<SearchCostDeclarations>;

internal sealed class SearchCostReceiptsValidator : CostSourceValidator<SearchCostReceipts>;

internal sealed class SearchCostInvoicesHandler(ICostSourceReader reader, ICurrentContext context)
    : IQueryHandler<SearchCostInvoices, CostSourcePage<CostSourceInvoice>>
{
    public Task<CostSourcePage<CostSourceInvoice>> Handle(SearchCostInvoices request, CancellationToken cancellationToken) =>
        reader.InvoicesAsync(context.CompanyId, CostSources.Of(request), cancellationToken);
}

internal sealed class SearchCostDeclarationsHandler(ICostSourceReader reader, ICurrentContext context)
    : IQueryHandler<SearchCostDeclarations, CostSourcePage<CostSourceDeclaration>>
{
    public Task<CostSourcePage<CostSourceDeclaration>> Handle(SearchCostDeclarations request, CancellationToken cancellationToken) =>
        reader.DeclarationsAsync(context.CompanyId, CostSources.Of(request), cancellationToken);
}

internal sealed class SearchCostReceiptsHandler(ICostSourceReader reader, ReceiptWarehouseAccess access, ICurrentContext context)
    : IQueryHandler<SearchCostReceipts, CostSourcePage<CostSourceReceipt>>
{
    public async Task<CostSourcePage<CostSourceReceipt>> Handle(SearchCostReceipts request, CancellationToken cancellationToken)
    {
        // Gestiunile nepermise se scot inainte de paginare, ca paginile si totalul sa fie numai ale documentelor pe care le vede utilizatorul.
        var warehouses = await access.FilterAsync(await reader.ReceiptWarehousesAsync(context.CompanyId, cancellationToken).ConfigureAwait(false), id => id,
            cancellationToken).ConfigureAwait(false);
        return warehouses.Count == 0
            ? new CostSourcePage<CostSourceReceipt>(0, [])
            : await reader.ReceiptsAsync(context.CompanyId, warehouses, CostSources.Of(request), cancellationToken).ConfigureAwait(false);
    }
}
