using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Purchasing.Application.Analysis;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Analysis;

/// <summary>Drumul documentului si al liniei (purch.usp_Document_Nodes, usp_OrderLine_Trace) si jurnalul de exceptii (usp_ExceptionLog_*), 02.04 A7.</summary>
public sealed class PurchaseTraceStore(IDbSession session) : IPurchaseTraceStore, IPurchaseExceptionWriter
{
    public async Task<(IReadOnlyList<TraceNodeData> Nodes, IReadOnlyList<TraceAttachedData> Attached)> GetNodesAsync(int companyId,
        IReadOnlyCollection<(string DocType, long DocId)> docs, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("purch.usp_Document_Nodes", new
        {
            CompanyId = companyId, Docs = JsonSerializer.Serialize(docs.Select(d => new { d.DocType, d.DocId })),
        }, ct)).ConfigureAwait(false);
        var nodes = (await grid.ReadAsync<TraceNodeData>().ConfigureAwait(false)).ToList();
        var attached = (await grid.ReadAsync<TraceAttachedData>().ConfigureAwait(false)).ToList();
        return (nodes, attached);
    }

    public async Task<(OrderLineQuantities Quantities, IReadOnlyList<OrderLineInvoice> Invoices)> GetOrderLineAsync(int companyId, long orderLineId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("purch.usp_OrderLine_Trace", new { CompanyId = companyId, OrderLineId = orderLineId }, ct))
            .ConfigureAwait(false);
        var q = await grid.ReadSingleAsync<OrderLineQuantities>().ConfigureAwait(false);
        var invoices = (await grid.ReadAsync<OrderLineInvoice>().ConfigureAwait(false)).ToList();
        return (q, invoices);
    }

    public async Task<IReadOnlyList<ExceptionLogRow>> ListExceptionsAsync(int companyId, DateOnly from, DateOnly to, string? code, int? approvedBy, int? partnerId, int skip,
        int take, CancellationToken ct) =>
        [.. await ExceptionsAsync(companyId, from, to, code, approvedBy, partnerId, skip, take, null, ct).ConfigureAwait(false)];

    public Task<IReadOnlyList<ExceptionLogRow>> ListAllExceptionsAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct) =>
        KeysetPages.ReadAllAsync<ExceptionLogRow>(last => ExceptionsAsync(companyId, from, to, null, null, null, 0, KeysetPages.Size, last?.Id, ct));

    private Task<IEnumerable<ExceptionLogRow>> ExceptionsAsync(int companyId, DateOnly from, DateOnly to, string? code, int? approvedBy, int? partnerId, int skip, int take,
        long? afterId, CancellationToken ct) =>
        session.Connection.QueryAsync<ExceptionLogRow>(session.Proc("purch.usp_ExceptionLog_List", new
        {
            CompanyId = companyId, FromUtc = RomaniaMidnightUtc(from), ToUtc = RomaniaMidnightUtc(to.AddDays(1)), ExceptionCode = code, ApprovedBy = approvedBy,
            PartnerId = partnerId, Skip = skip, Take = take, AfterId = afterId,
        }, ct));

    /// <summary>
    /// Inceputul zilei Romaniei (Europe/Bucharest) ca moment UTC: OccurredAt e UTC, iar perioada ceruta e in zile locale
    /// (altfel exceptiile dintre 00:00 si 02:00/03:00 ar cadea pe ziua anterioara).
    /// </summary>
    internal static DateTime RomaniaMidnightUtc(DateOnly day) =>
        TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), Romania);

    private static readonly TimeZoneInfo Romania = RomaniaTime.Zone;

    public Task WriteAsync(PurchaseExceptionDto exception, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return session.Connection.ExecuteAsync(session.Proc("purch.usp_ExceptionLog_Write", new
        {
            exception.CompanyId, exception.ExceptionCode, exception.DocType, exception.DocId, exception.DocLineId, exception.PartnerId, exception.AmountRon,
            Details = exception.DetailsJson, exception.RequestedBy, exception.ApprovedBy, Reason = exception.Reason.Length <= 500 ? exception.Reason : exception.Reason[..500],
        }, ct));
    }
}
