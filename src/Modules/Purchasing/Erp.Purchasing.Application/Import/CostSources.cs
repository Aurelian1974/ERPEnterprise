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

/// <summary>Documentul care a consumat o linie de cost (purch.LandedCostConsumption): NIR-ul de import sau repartizarea CA.</summary>
public enum CostLineConsumerKind : byte
{
    Receipt = 1,
    LandedCost = 2,
}

/// <summary>
/// O linie de cost de achizitie a facturii alese si, daca e deja repartizata, documentul care a consumat-o (R144). Pentru un document pe care utilizatorul nu il
/// poate vedea (NIR dintr-o gestiune nepermisa, repartizare CA cu un NIR tinta intr-o gestiune nepermisa) raman numai felul documentului: identificatorul, numarul si
/// data lipsesc (A4 8). NIR-ul in ciorna nu are numar; repartizarea CA nu are numar deloc.
/// </summary>
public sealed record CostInvoiceLine(long Id, short LineNumber, string VariantName, decimal NetAmountRon, CostLineConsumerKind? ConsumerKind, long? ConsumerId,
    string? ConsumerNumber, DateOnly? ConsumerDate);

/// <summary>Linia citita din baza, cu gestiunea NIR-ului consumator, dupa care se ascunde documentul.</summary>
public sealed record CostInvoiceLineData(CostInvoiceLine Line, int? ConsumerWarehouseId);

/// <summary>Textul cautat (cu caracterele speciale ale lui LIKE marcate literal) si pagina.</summary>
public sealed record CostSourceSearch(string? Text, int Skip, int Take);

public interface ICostSourceReader
{
    Task<CostSourcePage<CostSourceInvoice>> InvoicesAsync(int companyId, CostSourceSearch search, CancellationToken ct);

    Task<CostSourcePage<CostSourceDeclaration>> DeclarationsAsync(int companyId, CostSourceSearch search, CancellationToken ct);

    /// <summary>Gestiunile cu NIR-uri validate ale firmei, pentru restrangerea pe gestiunile utilizatorului.</summary>
    Task<IReadOnlyList<int>> ReceiptWarehousesAsync(int companyId, CancellationToken ct);

    Task<CostSourcePage<CostSourceReceipt>> ReceiptsAsync(int companyId, IReadOnlyCollection<int> warehouseIds, CostSourceSearch search, CancellationToken ct);

    /// <summary>Liniile de cost de achizitie ale unei facturi validate a firmei, cu documentul consumator; nimic pentru factura altei firme.</summary>
    Task<IReadOnlyList<CostInvoiceLineData>> InvoiceLinesAsync(int companyId, long invoiceId, CancellationToken ct);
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

/// <summary>Liniile de cost ale facturii alese pe a6-02 si a6-03, cu documentul care a consumat fiecare linie (R144).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceView)]
public sealed record ListCostInvoiceLines(long InvoiceId) : IQuery<IReadOnlyList<CostInvoiceLine>>;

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

/// <summary>
/// Interogarea cere numai dreptul pe facturi, deci documentul consumator se numeste doar daca utilizatorul l-ar putea deschide: NIR-ul cu Purch.Receipt.View pe
/// gestiunea lui, repartizarea CA cu toate NIR-urile ei tinta in gestiuni permise (ca la GetLandedCostAllocation, care altfel raspunde „nu exista”). Un utilizator fara
/// Purch.Receipt.View nu vede deci niciun document, numai felul lui; linia ramane marcata ca repartizata.
/// </summary>
internal sealed class ListCostInvoiceLinesHandler(ICostSourceReader reader, ILandedCostStore allocations, ReceiptWarehouseAccess warehouses, LandedCostReceiptAccess receipts,
    ICurrentContext context) : IQueryHandler<ListCostInvoiceLines, IReadOnlyList<CostInvoiceLine>>
{
    public async Task<IReadOnlyList<CostInvoiceLine>> Handle(ListCostInvoiceLines request, CancellationToken cancellationToken)
    {
        var rows = await reader.InvoiceLinesAsync(context.CompanyId, request.InvoiceId, cancellationToken).ConfigureAwait(false);
        var visibleAllocations = new Dictionary<long, bool>();
        var lines = new List<CostInvoiceLine>(rows.Count);
        foreach (var row in rows)
        {
            // Un document fara identificator sau fara gestiune citita e al altei firme: nu se numeste.
            var visible = row.Line.ConsumerKind switch
            {
                CostLineConsumerKind.Receipt => row.ConsumerWarehouseId is { } warehouse && await warehouses.CanSeeAsync(warehouse, cancellationToken).ConfigureAwait(false),
                CostLineConsumerKind.LandedCost => row.Line.ConsumerId is { } id && await AllocationVisibleAsync(id, visibleAllocations, cancellationToken).ConfigureAwait(false),
                _ => true,
            };
            lines.Add(visible ? row.Line : row.Line with { ConsumerId = null, ConsumerNumber = null, ConsumerDate = null });
        }

        return lines;
    }

    // Repartizarea se vede intreaga sau deloc (A6, „Gestiunile utilizatorului”); mai multe linii ale facturii au de regula aceeasi repartizare.
    private async Task<bool> AllocationVisibleAsync(long id, Dictionary<long, bool> known, CancellationToken ct)
    {
        if (!known.TryGetValue(id, out var visible))
        {
            var allocation = await allocations.GetAllocationAsync(context.CompanyId, id, ct).ConfigureAwait(false);
            visible = allocation is not null && await receipts.CanSeeAllAsync(allocation.Targets.Select(t => t.ReceiptId), ct).ConfigureAwait(false);
            known[id] = visible;
        }

        return visible;
    }
}
