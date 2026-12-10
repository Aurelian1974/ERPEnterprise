using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Depreciation;

namespace Erp.FixedAssets.Infrastructure.Depreciation;

/// <summary>Fisele de amortizare lunare (fa.usp_DepreciationRun_Generate, _Get, _List, _Cancel), in tranzactia sesiunii.</summary>
public sealed class DepreciationRunStore(IDbSession session) : IDepreciationRunStore
{
    public async Task<long> GenerateAsync(int companyId, int userId, DateOnly periodMonth, int transactionTypeId, DepreciationRunOrigin origin,
        CancellationToken ct) =>
        await session.Connection.ExecuteScalarAsync<long>(Command("fa.usp_DepreciationRun_Generate", new
        {
            CompanyId = companyId, UserId = userId, PeriodMonth = Date(periodMonth), TransactionTypeId = transactionTypeId, GeneratedBy = (byte)origin,
            Simulate = false,
        }, ct)).ConfigureAwait(false);

    public async Task<DepreciationRunData> SimulateAsync(int companyId, int userId, DateOnly periodMonth, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_DepreciationRun_Generate", new
        {
            CompanyId = companyId, UserId = userId, PeriodMonth = Date(periodMonth), TransactionTypeId = 0, GeneratedBy = (byte)DepreciationRunOrigin.User,
            Simulate = true,
        }, ct)).ConfigureAwait(false);
        return (await ReadAsync(grid).ConfigureAwait(false))!;
    }

    public async Task<DepreciationRunData?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_DepreciationRun_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        return await ReadAsync(grid).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<DepreciationRunListRecord>> ListAsync(int companyId, int? year, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<ListRow>(Command("fa.usp_DepreciationRun_List", new { CompanyId = companyId, Year = year }, ct))
            .ConfigureAwait(false)).Select(r => new DepreciationRunListRecord(r.Id, DateOnly.FromDateTime(r.PeriodMonth), r.Number, r.Status, r.BookAmount,
                r.TaxAmount, r.IfrsAmount, r.SurplusAmount, r.AssetCount, r.ExceptionCount, r.GeneratedAt, r.ValidatedAt))];

    public async Task<byte[]> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct) =>
        await session.Connection.ExecuteScalarAsync<byte[]>(Command("fa.usp_DepreciationRun_Cancel", new
        {
            CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion,
        }, ct)).ConfigureAwait(false) ?? [];

    public async Task<ValidatedDepreciationRun> ValidateAsync(int companyId, int userId, long id, byte[] rowVersion, string number, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_DepreciationRun_Validate", new
        {
            CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, Number = number,
        }, ct)).ConfigureAwait(false);
        var version = await grid.ReadSingleAsync<byte[]>().ConfigureAwait(false);
        var completed = (await grid.ReadAsync<CompletedAsset>().ConfigureAwait(false)).ToList();
        return new ValidatedDepreciationRun(version, completed);
    }

    public async Task<byte[]> ReverseAsync(int companyId, int userId, long id, byte[] rowVersion, string reason, CancellationToken ct) =>
        await session.Connection.ExecuteScalarAsync<byte[]>(Command("fa.usp_DepreciationRun_Reverse", new
        {
            CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, Reason = reason,
        }, ct)).ConfigureAwait(false) ?? [];

    public async Task<IReadOnlyList<DepreciationAccountingLine>> AccountingAsync(int companyId, long id, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<DepreciationAccountingLine>(Command("fa.usp_DepreciationRun_Accounting", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false)];

    private static async Task<DepreciationRunData?> ReadAsync(SqlMapper.GridReader grid)
    {
        var header = (await grid.ReadAsync<HeaderRow>().ConfigureAwait(false)).FirstOrDefault();
        if (header is null)
        {
            return null;
        }

        var aggregates = (await grid.ReadAsync<DepreciationRunAggregate>().ConfigureAwait(false)).ToList();
        var exceptions = (await grid.ReadAsync<DepreciationRunExceptionDto>().ConfigureAwait(false)).ToList();
        var catchUps = (await grid.ReadAsync<CatchUpRow>().ConfigureAwait(false))
            .Select(c => new DepreciationCatchUp(c.AssetId, c.InventoryNumber, c.Name, c.BookCode, DateOnly.FromDateTime(c.PlanMonth), c.Amount, c.Reason))
            .ToList();
        return new DepreciationRunData(new DepreciationRunHeader(header.Id, DateOnly.FromDateTime(header.PeriodMonth), header.Number, header.Status,
            header.BookAmount, header.TaxAmount, header.IfrsAmount, header.SurplusAmount, header.AssetCount)
        {
            TransactionTypeId = header.TransactionTypeId, GeneratedBy = header.GeneratedBy, GeneratedAt = header.GeneratedAt, ValidatedAt = header.ValidatedAt,
            ReversalDate = header.ReversalDate is { } r ? DateOnly.FromDateTime(r) : null, ReversalReason = header.ReversalReason, RowVersion = header.RowVersion,
        }, aggregates, exceptions, catchUps);
    }

    private static DateTime Date(DateOnly value) => value.ToDateTime(TimeOnly.MinValue);

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    // Coloanele optionale lipsesc din simulare: Dapper le lasa null.
    private sealed class HeaderRow
    {
        public long? Id { get; init; }
        public DateTime PeriodMonth { get; init; }
        public string? Number { get; init; }
        public byte Status { get; init; }
        public decimal BookAmount { get; init; }
        public decimal TaxAmount { get; init; }
        public decimal IfrsAmount { get; init; }
        public decimal SurplusAmount { get; init; }
        public int AssetCount { get; init; }
        public int? TransactionTypeId { get; init; }
        public byte? GeneratedBy { get; init; }
        public DateTime? GeneratedAt { get; init; }
        public DateTime? ValidatedAt { get; init; }
        public DateTime? ReversalDate { get; init; }
        public string? ReversalReason { get; init; }
        public byte[]? RowVersion { get; init; }
    }

    private sealed record CatchUpRow(long AssetId, string? InventoryNumber, string Name, string BookCode, DateTime PlanMonth, decimal Amount, string? Reason);

    private sealed record ListRow(long Id, DateTime PeriodMonth, string? Number, byte Status, decimal BookAmount, decimal TaxAmount, decimal IfrsAmount,
        decimal SurplusAmount, int AssetCount, int ExceptionCount, DateTime GeneratedAt, DateTime? ValidatedAt);
}
