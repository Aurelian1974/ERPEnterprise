using Erp.Core.Contracts;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.Analysis;

// Vanzari V7 (02.03, V7 3.6): drumul documentului pornit dupa numar si drumul pe lot.

/// <summary>Un document gasit dupa numar (prefix), cu data si clientul, pentru alegerea lui in drumul documentului.</summary>
public sealed record SalesDocumentFound(long DocumentId, string? Number, DateOnly DocDate, string? PartnerName);

/// <summary>Un document din drumul lotului: identificatorul si numarul lui.</summary>
public sealed record LotTraceDocument(long Id, string Number);

/// <summary>O livrare a lotului: avizul, clientul, varianta, cantitatea din lot, comanda, facturile si retururile liniei.</summary>
public sealed record LotTraceRow(long DeliveryNoteId, string? DeliveryNoteNumber, DateOnly DocDate, int PartnerId, string PartnerName, int ItemVariantId,
    string VariantCode, string VariantName, string? LotCode, DateOnly? ExpiryDate, decimal QtyBase, long? OrderId, string? OrderNumber,
    IReadOnlyList<LotTraceDocument> Invoices, IReadOnlyList<LotTraceDocument> Returns);

public sealed record LotTraceReport(string LotCode, IReadOnlyList<LotTraceRow> Rows, decimal QtyBase, int Customers);

public sealed record LotTraceData(long DeliveryNoteId, string? DeliveryNoteNumber, DateOnly DocDate, int PartnerId, string PartnerName, int ItemVariantId,
    string VariantCode, string VariantName, string? LotCode, DateOnly? ExpiryDate, decimal QtyBase, long? OrderId, string? OrderNumber, string? Invoices,
    string? Returns);

/// <summary>Documentele de tipul dat al caror numar incepe cu textul dat (cel mult 20, cele mai noi intai).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReportView)]
public sealed record FindSalesDocument(string DocumentType, string Number) : IQuery<IReadOnlyList<SalesDocumentFound>>;

/// <summary>Livrarile lotului (codul exact) catre clienti, cu documentele dinainte si de dupa aviz.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReportView)]
public sealed record GetSalesLotTrace(string LotCode) : IQuery<LotTraceReport>;

internal sealed class TraceSearchHandlers(ISalesCatalogReportStore store, ICurrentContext context)
    : IQueryHandler<FindSalesDocument, IReadOnlyList<SalesDocumentFound>>, IQueryHandler<GetSalesLotTrace, LotTraceReport>
{
    private static readonly HashSet<string> Types = new(StringComparer.Ordinal)
    {
        "Sales.Quote", "Sales.Order", "Sales.Proforma", "Sales.DeliveryOrder", "Sales.DeliveryNote", "Sales.Invoice", "Sales.CreditNote", "Sales.CustomerReturn",
    };

    public async Task<IReadOnlyList<SalesDocumentFound>> Handle(FindSalesDocument request, CancellationToken cancellationToken)
    {
        var number = (request.Number ?? string.Empty).Trim();
        if (!Types.Contains(request.DocumentType ?? string.Empty) || number.Length is 0 or > 30)
        {
            return [];
        }

        return await store.FindDocumentAsync(context.CompanyId, request.DocumentType!, number, cancellationToken).ConfigureAwait(false);
    }

    public async Task<LotTraceReport> Handle(GetSalesLotTrace request, CancellationToken cancellationToken)
    {
        var code = (request.LotCode ?? string.Empty).Trim();
        if (code.Length is 0 or > 50)
        {
            return new LotTraceReport(code, [], 0m, 0);
        }

        var rows = (await store.GetLotTraceAsync(context.CompanyId, code, cancellationToken).ConfigureAwait(false))
            .Select(d => new LotTraceRow(d.DeliveryNoteId, d.DeliveryNoteNumber, d.DocDate, d.PartnerId, d.PartnerName, d.ItemVariantId, d.VariantCode, d.VariantName,
                d.LotCode, d.ExpiryDate, d.QtyBase, d.OrderId, d.OrderNumber, Documents(d.Invoices), Documents(d.Returns))).ToList();
        return new LotTraceReport(code, rows, rows.Sum(r => r.QtyBase), rows.Select(r => r.PartnerId).Distinct().Count());
    }

    /// <summary>„id:numar;id:numar” din procedura, in lista de documente.</summary>
    public static IReadOnlyList<LotTraceDocument> Documents(string? text) =>
        string.IsNullOrEmpty(text) ? [] : [.. text.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(part =>
        {
            var at = part.IndexOf(':', StringComparison.Ordinal);
            return new LotTraceDocument(long.Parse(part.AsSpan(0, at), System.Globalization.CultureInfo.InvariantCulture), part[(at + 1)..]);
        })];
}
