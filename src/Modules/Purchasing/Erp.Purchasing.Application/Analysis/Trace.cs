using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Analysis;

// Drumul documentului si al liniei de comanda, jurnalul de exceptii (02.04 A7 3.4, 3.5, 4.3, 4.4; pasul A7.1). Drumul e o citire a legaturilor din Nucleu
// (core.DocumentLink, in ambele sensuri), completata cu datele documentelor de achizitie si cu partea platita din Finante.

/// <summary>Datele unui document de achizitie de pe drum (purch.usp_Document_Nodes). Pending: ce asteapta ramura (NOT_RECEIVED, NOT_INVOICED, ...).</summary>
public sealed record TraceNodeData(string DocType, long DocId, string? Number, DateOnly? DocDate, byte? Status, string? PartnerName, decimal? ValueRon, string? ValidatedByName,
    string? Pending);

/// <summary>Un document atasat altuia fara legatura in Nucleu: PV-ul de diferente al NIR-ului, documentul CA al unei diferente de pret acceptate.</summary>
public sealed record TraceAttachedData(string ParentType, long ParentId, string DocType, long DocId, string? Number, DateOnly? DocDate);

/// <summary>Legatura spre nodul parinte: grupul de consum si cantitatea preluata.</summary>
public sealed record TraceLinkDto(string ConsumptionGroup, decimal? Qty, decimal? Amount, byte State);

/// <summary>
/// Un nod al drumului (A7 3.4): Depth negativ = sursa (amonte), pozitiv = generat din el (aval), 0 = documentul cerut. ParentType/ParentId e nodul de care e legat.
/// PaidRon si IsPaymentBlocked doar pentru facturi (Finante F3); IsCancelled pentru documentele anulate, afisate taiate.
/// </summary>
public sealed record TraceNodeDto(string DocumentType, long DocumentId, int Depth, string? ParentType, long? ParentId, string? Number, DateOnly? DocDate, byte? Status,
    string? PartnerName, decimal? ValueRon, string? ValidatedByName, string? Pending, IReadOnlyList<TraceLinkDto> Links, decimal? PaidRon, bool IsCancelled);

public sealed record DocumentTraceDto(string DocumentType, long DocumentId, IReadOnlyList<TraceNodeDto> Nodes);

/// <summary>Drumul liniei de comanda (A7 3.4), in UM de baza; PaidRon e partea platita din valoarea facturata a liniei.</summary>
public sealed record OrderLineTraceDto(long OrderLineId, decimal OrderedQty, decimal ConfirmedQty, decimal ReceivedQty, decimal AcceptedQty, decimal RefusedQty,
    decimal ReturnedQty, decimal InvoicedQty, decimal CreditedQty, decimal InvoicedRon, decimal PaidRon);

public sealed record OrderLineQuantities(decimal OrderedQty, decimal ConfirmedQty, decimal ReceivedQty, decimal AcceptedQty, decimal RefusedQty, decimal ReturnedQty,
    decimal InvoicedQty, decimal CreditedQty);

public sealed record OrderLineInvoice(long InvoiceId, decimal LineValueRon, decimal InvoiceValueRon, decimal InvoiceTotalRon);

public sealed record ExceptionLogRow(long Id, DateTime OccurredAt, string ExceptionCode, string DocType, long DocId, long? DocLineId, string? DocNumber, int? PartnerId,
    string? PartnerName, decimal? AmountRon, string? Details, int RequestedBy, string RequestedByName, int ApprovedBy, string ApprovedByName, string Reason);

public interface IPurchaseTraceStore
{
    Task<(IReadOnlyList<TraceNodeData> Nodes, IReadOnlyList<TraceAttachedData> Attached)> GetNodesAsync(int companyId, IReadOnlyCollection<(string DocType, long DocId)> docs,
        CancellationToken ct);

    Task<(OrderLineQuantities Quantities, IReadOnlyList<OrderLineInvoice> Invoices)> GetOrderLineAsync(int companyId, long orderLineId, CancellationToken ct);

    /// <summary>Toate exceptiile perioadei, pentru raport: citite pe pagini, fara limita ecranului.</summary>
    Task<IReadOnlyList<ExceptionLogRow>> ListAllExceptionsAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct);

    Task<IReadOnlyList<ExceptionLogRow>> ListExceptionsAsync(int companyId, DateOnly from, DateOnly to, string? code, int? approvedBy, int? partnerId, int skip, int take,
        CancellationToken ct);
}

/// <summary>
/// Documentele de achizitie scoase din circuit, dupa starea lor: 9 anulat la toate; 4 stornat la NIR, retur, factura, nota de credit si DVI (la comanda si la
/// necesar, 4 inseamna inchis). A2 respins 7 nu e anulare.
/// </summary>
internal static class TraceRules
{
    public static bool IsCancelled(string docType, byte? status) => status == 9 || (status == 4 && docType is PurchaseDocumentTypes.GoodsReceipt
        or PurchaseDocumentTypes.SupplierReturn or PurchaseDocumentTypes.SupplierInvoice or PurchaseDocumentTypes.SupplierCreditNote
        or PurchaseDocumentTypes.ImportCustomsDeclaration);

    public static bool IsInvoice(string docType) => docType is PurchaseDocumentTypes.SupplierInvoice;
}

/// <summary>Drumul documentului in ambele sensuri, recursiv (A7 3.4); documentele din afara Achizitiilor apar cu tipul si identificatorul lor.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReportView)]
public sealed record GetDocumentTrace(string DocumentType, long DocumentId) : IQuery<DocumentTraceDto>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReportView)]
public sealed record GetOrderLineTrace(long OrderLineId) : IQuery<OrderLineTraceDto>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ExceptionLogView)]
public sealed record ListExceptionLog(DateOnly From, DateOnly To, string? ExceptionCode = null, int? ApprovedBy = null, int? PartnerId = null, int Skip = 0, int Take = 200)
    : IQuery<IReadOnlyList<ExceptionLogRow>>;

/// <summary>Jurnalul de excepții pentru export (A7 10): toate excepțiile perioadei, nu o pagină de ecran.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ExceptionLogView)]
public sealed record ListAllExceptions(DateOnly From, DateOnly To) : IQuery<IReadOnlyList<ExceptionLogRow>>;

internal sealed class GetDocumentTraceHandler(IDocumentLinkService links, IPurchaseTraceStore store, IOpenItemAllocationQuery allocations, ICurrentContext context)
    : IQueryHandler<GetDocumentTrace, DocumentTraceDto>
{
    public async Task<DocumentTraceDto> Handle(GetDocumentTrace request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var trail = await links.GetTrailAsync(new DocumentRef(PurchaseDocumentTypes.Module, request.DocumentType, request.DocumentId), cancellationToken, includeInactive: true)
            .ConfigureAwait(false);

        // Un nod pe document: adancimea cea mai mica, parintele de pe calea cea mai scurta si toate legaturile spre el.
        var nodes = new Dictionary<(string, long), (int Depth, DocumentRef? Parent, List<TraceLinkDto> Links)>
        {
            [(request.DocumentType, request.DocumentId)] = (0, null, []),
        };
        foreach (var link in trail.Links.OrderBy(l => l.Depth))
        {
            var other = link.Direction < 0 ? link.Source : link.Dest;
            var parent = link.Direction < 0 ? link.Dest : link.Source;
            var key = (other.DocumentType, other.DocumentId);
            var depth = link.Direction < 0 ? -link.Depth : link.Depth;
            if (!nodes.TryGetValue(key, out var node))
            {
                node = (depth, parent, []);
                nodes[key] = node;
            }

            if (node.Parent is { } p && p.DocumentType == parent.DocumentType && p.DocumentId == parent.DocumentId)
            {
                node.Links.Add(new TraceLinkDto(link.ConsumptionGroup, link.Qty, link.Amount, (byte)link.State));
            }
        }

        var (data, attached) = await store.GetNodesAsync(companyId, [.. nodes.Keys], cancellationToken).ConfigureAwait(false);
        var byKey = data.ToDictionary(d => (d.DocType, d.DocId));
        var result = new List<TraceNodeDto>();
        foreach (var ((type, id), node) in nodes.OrderBy(n => n.Value.Depth))
        {
            var d = byKey.GetValueOrDefault((type, id));
            decimal? paid = null;
            if (TraceRules.IsInvoice(type) && d is not null)
            {
                paid = await allocations.GetAllocatedAmountAsync(companyId, type, id, cancellationToken).ConfigureAwait(false);
            }

            result.Add(new TraceNodeDto(type, id, node.Depth, node.Parent?.DocumentType, node.Parent?.DocumentId, d?.Number, d?.DocDate, d?.Status, d?.PartnerName, d?.ValueRon,
                d?.ValidatedByName, d?.Pending, [.. node.Links.GroupBy(l => (l.ConsumptionGroup, l.State))
                    .Select(g => new TraceLinkDto(g.Key.ConsumptionGroup, g.Sum(x => x.Qty ?? 0m), g.Any(x => x.Amount is not null) ? g.Sum(x => x.Amount ?? 0m) : null, g.Key.State))],
                // Legaturile inchise arata anulat numai documentul facut din cel cerut, nu si sursa lui (comanda unui NIR stornat ramane in lucru); sursa e
                // anulata sau stornata dupa starea ei.
                paid, TraceRules.IsCancelled(type, d?.Status) || (node.Depth > 0 && node.Links.Count > 0 && node.Links.All(l => l.State == 0))));
            foreach (var a in attached.Where(a => a.ParentType == type && a.ParentId == id))
            {
                var sign = node.Depth < 0 ? -1 : 1;
                result.Add(new TraceNodeDto(a.DocType, a.DocId, node.Depth + sign, type, id, a.Number, a.DocDate, null, null, null, null, null, [], null, false));
            }
        }

        return new DocumentTraceDto(request.DocumentType, request.DocumentId, result);
    }
}

internal sealed class GetOrderLineTraceHandler(IPurchaseTraceStore store, IOpenItemAllocationQuery allocations, IPrecisionService precision, ICurrentContext context)
    : IQueryHandler<GetOrderLineTrace, OrderLineTraceDto>
{
    public async Task<OrderLineTraceDto> Handle(GetOrderLineTrace request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var amounts = await precision.ResolveAsync(companyId, null, null, cancellationToken).ConfigureAwait(false);
        var (q, invoices) = await store.GetOrderLineAsync(companyId, request.OrderLineId, cancellationToken).ConfigureAwait(false);

        // Partea platita: alocarea facturii (cu TVA, in moneda partidei) repartizata pe linie dupa ponderea ei in total.
        decimal paid = 0m;
        foreach (var invoice in invoices)
        {
            var allocated = await allocations.GetAllocatedAmountAsync(companyId, PurchaseDocumentTypes.SupplierInvoice, invoice.InvoiceId, cancellationToken).ConfigureAwait(false);
            if (allocated != 0m && invoice.InvoiceValueRon != 0m)
            {
                paid += PrecisionRounding.Amount(Math.Min(1m, allocated / (invoice.InvoiceTotalRon == 0m ? invoice.InvoiceValueRon : invoice.InvoiceTotalRon))
                    * invoice.LineValueRon, amounts);
            }
        }

        return new OrderLineTraceDto(request.OrderLineId, q.OrderedQty, q.ConfirmedQty, q.ReceivedQty, q.AcceptedQty, q.RefusedQty, q.ReturnedQty, q.InvoicedQty, q.CreditedQty,
            invoices.Sum(i => i.LineValueRon), paid);
    }
}

internal sealed class ListExceptionLogHandler(IPurchaseTraceStore store, ICurrentContext context) : IQueryHandler<ListExceptionLog, IReadOnlyList<ExceptionLogRow>>
{
    public Task<IReadOnlyList<ExceptionLogRow>> Handle(ListExceptionLog request, CancellationToken cancellationToken) =>
        store.ListExceptionsAsync(context.CompanyId, request.From, request.To, request.ExceptionCode, request.ApprovedBy, request.PartnerId, Math.Max(0, request.Skip),
            Math.Clamp(request.Take, 1, 1000), cancellationToken);
}

internal sealed class ListAllExceptionsHandler(IPurchaseTraceStore store, ICurrentContext context) : IQueryHandler<ListAllExceptions, IReadOnlyList<ExceptionLogRow>>
{
    public Task<IReadOnlyList<ExceptionLogRow>> Handle(ListAllExceptions request, CancellationToken cancellationToken) =>
        store.ListAllExceptionsAsync(context.CompanyId, request.From, request.To, cancellationToken);
}
