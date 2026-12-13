using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Operations;

namespace Erp.FixedAssets.Infrastructure.Operations;

/// <summary>Repartizarea soldurilor pe analitice (fa.usp_AnalyticAllocation_*, M4.1c), in tranzactia sesiunii.</summary>
public sealed class AnalyticAllocationStore(IDbSession session) : IAnalyticAllocationStore
{
    public async Task<IReadOnlyList<AnalyticAllocationPreviewLineDto>> PreviewAsync(int companyId, DateOnly date, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<PreviewRow>(Command("fa.usp_AnalyticAllocation_Preview",
            new { CompanyId = companyId, Date = date.ToDateTime(TimeOnly.MinValue) }, ct)).ConfigureAwait(false))
            .Select(r => new AnalyticAllocationPreviewLineDto(r.AssetId, r.InventoryNumber, r.Name, r.AssetGroupId, r.CostCenterId, r.AccountAnalytic,
                FaAmounts.Money(r.GrossValue), FaAmounts.Money(r.AccumulatedDepreciation), FaAmounts.Money(r.Impairment)))];

    public async Task<IReadOnlyList<AnalyticAllocationDto>> ListAsync(int companyId, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ListRow>(Command("fa.usp_AnalyticAllocation_List", new { CompanyId = companyId }, ct))
            .ConfigureAwait(false);
        return [.. rows.Select(r => new AnalyticAllocationDto(r.Id, AllocationAccounting.Number(r.Id), DateOnly.FromDateTime(r.AllocationDate), r.Status,
            r.Notes, r.ReversalDate is { } d ? DateOnly.FromDateTime(d) : null, r.ReversalReason, r.CreatedAt, r.AssetCount, FaAmounts.Money(r.GrossValue),
            FaAmounts.Money(r.AccumulatedDepreciation), FaAmounts.Money(r.Impairment), r.RowVersion))];
    }

    public Task<SavedAnalyticAllocation> CreateAsync(int companyId, int userId, DateOnly date, string? notes, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SavedAnalyticAllocation>(Command("fa.usp_AnalyticAllocation_Create",
            new { CompanyId = companyId, UserId = userId, Date = date.ToDateTime(TimeOnly.MinValue), Notes = notes }, ct));

    public Task<SavedAnalyticAllocation> ReverseAsync(int companyId, int userId, long id, byte[] rowVersion, DateOnly reversalDate, string reason,
        CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SavedAnalyticAllocation>(Command("fa.usp_AnalyticAllocation_Reverse", new
        {
            CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, ReversalDate = reversalDate.ToDateTime(TimeOnly.MinValue),
            Reason = reason,
        }, ct));

    public async Task<IReadOnlyList<AnalyticAllocationAccountingLine>> AccountingAsync(int companyId, long id, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<AnalyticAllocationAccountingLine>(Command("fa.usp_AnalyticAllocation_Accounting",
            new { CompanyId = companyId, Id = id }, ct)).ConfigureAwait(false)];

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record ListRow(long Id, DateTime AllocationDate, byte Status, string? Notes, DateTime? ReversalDate, string? ReversalReason,
        DateTime CreatedAt, int AssetCount, decimal GrossValue, decimal AccumulatedDepreciation, decimal Impairment, byte[] RowVersion);

    private sealed record PreviewRow(long AssetId, string? InventoryNumber, string Name, int AssetGroupId, int? CostCenterId, string? AccountAnalytic,
        decimal GrossValue, decimal AccumulatedDepreciation, decimal Impairment);
}
