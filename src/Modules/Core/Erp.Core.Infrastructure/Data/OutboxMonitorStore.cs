using System.Data;
using Dapper;
using Erp.Core.Application.Integration;
using Erp.Core.Contracts;

namespace Erp.Core.Infrastructure.Data;

/// <summary>Monitorul de integrari prin core.usp_Outbox_Summary / _Search / _Get / _Retry (NET-06).</summary>
public sealed class OutboxMonitorStore(IDbSession session) : IOutboxMonitorStore
{
    public async Task<OutboxSummaryDto> GetSummaryAsync(int userId, DateTime now, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<SummaryRow>(Command("core.usp_Outbox_Summary", new { UserId = userId, Now = now }, ct))
            .ConfigureAwait(false);
        return new OutboxSummaryDto(row.Pending, row.OldestPendingAt is { } o ? Utc(o) : null, row.Failed, row.ProcessedLast24h, row.AverageProcessingMs);
    }

    public async Task<OutboxPageDto> SearchAsync(OutboxSearchCriteria criteria, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("core.usp_Outbox_Search", new
        {
            criteria.UserId, criteria.Status, EventType = new DbString { Value = criteria.EventType, Length = 200 }, criteria.From, criteria.To,
            Search = new DbString { Value = criteria.Search, Length = 100 }, criteria.Offset, criteria.PageSize,
        }, ct)).ConfigureAwait(false);
        var rows = (await grid.ReadAsync<Row>().ConfigureAwait(false)).ToList();
        var types = (await grid.ReadAsync<string>().ConfigureAwait(false)).ToList();
        var items = rows.Select(r => new OutboxMessageRowDto(r.Id, Utc(r.CreatedAt), r.EventType, r.EventVersion, r.CompanyName, r.Status, r.Attempts,
            r.ProcessedAt is { } p ? Utc(p) : null, r.DurationMs, r.LastError)).ToList();
        return new OutboxPageDto(items, rows.Count == 0 ? 0 : rows[0].TotalCount, types);
    }

    public async Task<OutboxMessageDetailDto?> GetAsync(int userId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("core.usp_Outbox_Get", new { UserId = userId, Id = id }, ct))
            .ConfigureAwait(false);
        var row = await grid.ReadSingleOrDefaultAsync<DetailRow>().ConfigureAwait(false);
        var consumers = (await grid.ReadAsync<ConsumerRow>().ConfigureAwait(false))
            .Select(c => new OutboxConsumerDto(c.Consumer, Utc(c.ProcessedAt))).ToList();
        return row is null ? null : new OutboxMessageDetailDto(row.Id, row.EventId, row.EventType, row.EventVersion, row.CompanyId, row.CompanyName,
            row.CorrelationId, Utc(row.OccurredAt), Utc(row.CreatedAt), row.Status, row.Attempts, row.NextAttemptAt is { } n ? Utc(n) : null,
            row.ProcessedAt is { } p ? Utc(p) : null, row.LastError, row.Payload, consumers);
    }

    public Task<int> RetryAsync(int userId, IReadOnlyCollection<long>? ids, CancellationToken ct)
    {
        var table = new DataTable();
        table.Columns.Add("Id", typeof(long));
        foreach (var id in ids ?? [])
        {
            table.Rows.Add(id);
        }

        return session.Connection.QuerySingleAsync<int>(Command("core.usp_Outbox_Retry",
            new { UserId = userId, Ids = table.AsTableValuedParameter("core.BigIdList"), All = ids is null }, ct));
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private sealed record SummaryRow(int Pending, DateTime? OldestPendingAt, int Failed, int ProcessedLast24h, long? AverageProcessingMs);

    private sealed record Row(long Id, DateTime CreatedAt, string EventType, int EventVersion, string? CompanyName, byte Status, int Attempts,
        DateTime? ProcessedAt, long? DurationMs, string? LastError, int TotalCount);

    private sealed record DetailRow(long Id, Guid EventId, string EventType, int EventVersion, int? CompanyId, string? CompanyName, Guid CorrelationId,
        DateTime OccurredAt, DateTime CreatedAt, byte Status, int Attempts, DateTime? NextAttemptAt, DateTime? ProcessedAt, string? LastError,
        string Payload);

    private sealed record ConsumerRow(string Consumer, DateTime ProcessedAt);
}
