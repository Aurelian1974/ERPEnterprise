using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Analysis;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Analysis;

/// <summary>Drumul documentului si al liniei (purch.usp_Document_Nodes, usp_OrderLine_Trace) si jurnalul de exceptii (usp_ExceptionLog_*), 02.04 A7.</summary>
public sealed class PurchaseTraceStore(IDbSession session) : IPurchaseTraceStore, IPurchaseExceptionWriter
{
    public async Task<(IReadOnlyList<TraceNodeData> Nodes, IReadOnlyList<TraceAttachedData> Attached)> GetNodesAsync(int companyId,
        IReadOnlyCollection<(string DocType, long DocId)> docs, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("purch.usp_Document_Nodes", new
        {
            CompanyId = companyId, Docs = JsonSerializer.Serialize(docs.Select(d => new { d.DocType, d.DocId })),
        }, ct)).ConfigureAwait(false);
        var nodes = (await grid.ReadAsync<NodeRow>().ConfigureAwait(false)).Select(n => new TraceNodeData(n.DocType, n.DocId, n.Number, ToDate(n.DocDate), n.Status,
            n.PartnerName, n.ValueRon, n.ValidatedByName, n.Pending)).ToList();
        var attached = (await grid.ReadAsync<AttachedRow>().ConfigureAwait(false)).Select(a => new TraceAttachedData(a.ParentType, a.ParentId, a.DocType, a.DocId, a.Number,
            ToDate(a.DocDate))).ToList();
        return (nodes, attached);
    }

    public async Task<(OrderLineQuantities Quantities, IReadOnlyList<OrderLineInvoice> Invoices)> GetOrderLineAsync(int companyId, long orderLineId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("purch.usp_OrderLine_Trace", new { CompanyId = companyId, OrderLineId = orderLineId }, ct))
            .ConfigureAwait(false);
        var q = await grid.ReadSingleAsync<OrderLineQuantities>().ConfigureAwait(false);
        var invoices = (await grid.ReadAsync<OrderLineInvoice>().ConfigureAwait(false)).ToList();
        return (q, invoices);
    }

    public async Task<IReadOnlyList<ExceptionLogRow>> ListExceptionsAsync(int companyId, DateOnly from, DateOnly to, string? code, int? approvedBy, int? partnerId, int skip,
        int take, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<ExceptionLogRow>(Command("purch.usp_ExceptionLog_List", new
        {
            CompanyId = companyId, FromUtc = RomaniaMidnightUtc(from), ToUtc = RomaniaMidnightUtc(to.AddDays(1)), ExceptionCode = code, ApprovedBy = approvedBy,
            PartnerId = partnerId, Skip = skip, Take = take,
        }, ct)).ConfigureAwait(false)];

    /// <summary>
    /// Inceputul zilei Romaniei (Europe/Bucharest) ca moment UTC: OccurredAt e UTC, iar perioada ceruta e in zile locale
    /// (altfel exceptiile dintre 00:00 si 02:00/03:00 ar cadea pe ziua anterioara).
    /// </summary>
    internal static DateTime RomaniaMidnightUtc(DateOnly day) =>
        TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), Romania);

    private static readonly TimeZoneInfo Romania = TimeZoneInfo.FindSystemTimeZoneById("Europe/Bucharest");

    public Task WriteAsync(PurchaseExceptionDto exception, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return session.Connection.ExecuteAsync(Command("purch.usp_ExceptionLog_Write", new
        {
            exception.CompanyId, exception.ExceptionCode, exception.DocType, exception.DocId, exception.DocLineId, exception.PartnerId, exception.AmountRon,
            Details = exception.DetailsJson, exception.RequestedBy, exception.ApprovedBy, Reason = exception.Reason.Length <= 500 ? exception.Reason : exception.Reason[..500],
        }, ct));
    }

    private static DateOnly? ToDate(DateTime? value) => value is { } v ? DateOnly.FromDateTime(v) : null;

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, null, CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record NodeRow(string DocType, long DocId, string? Number, DateTime? DocDate, byte? Status, string? PartnerName, decimal? ValueRon, string? ValidatedByName,
        string? Pending);

    private sealed record AttachedRow(string ParentType, long ParentId, string DocType, long DocId, string? Number, DateTime? DocDate);
}
