using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Inventory.Application.Reports;
using Microsoft.Data.SqlClient;

namespace Erp.Inventory.Infrastructure.Reports;

/// <summary>
/// Vechimea stocului, intervalele, propunerile de depreciere, stocul sub minim si rotatia (02.05, S7 3.4, 3.5), prin inv.usp_StockAging_Report,
/// inv.usp_AgingBucket_*, inv.usp_DepreciationProposal_*, inv.usp_StockBelowMin_Report, inv.usp_StockRotation_Report.
/// </summary>
public sealed class StockAnalysisStore(IDbSession session) : IStockAnalysisStore
{
    private static readonly InventorySqlErrors Errors = new();

    private static DateTime Date(DateOnly date) => date.ToDateTime(TimeOnly.MinValue);

    private static async Task<T> Translated<T>(Func<Task<T>> call)
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (SqlException e) when (Errors.Errors.TryGetValue(e.Number, out var error))
        {
            throw new ErpException(error.Kind, error.Code, e.Message, e);
        }
    }

    public async Task<StockAgingData> AgingAsync(int companyId, DateOnly atDate, int? warehouseId, int? itemVariantId, short? noMovementDays,
        CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("inv.usp_StockAging_Report", new
        {
            CompanyId = companyId, AtDate = Date(atDate), WarehouseId = warehouseId, ItemVariantId = itemVariantId, NoMovementDays = noMovementDays,
        }, ct, commandTimeout: 300)).ConfigureAwait(false);
        var buckets = (await grid.ReadAsync<AgingBucketDto>().ConfigureAwait(false)).ToList();
        var keys = (await grid.ReadAsync<StockAgingKey>().ConfigureAwait(false)).ToList();
        var pieces = (await grid.ReadAsync<StockAgingPiece>().ConfigureAwait(false)).ToList();
        return new StockAgingData(buckets, keys, pieces);
    }

    public async Task<short> NoMovementDaysAsync(int companyId, CancellationToken ct) =>
        await session.Connection.QuerySingleOrDefaultAsync<short?>(session.Sql(
            "SELECT NoMovementDays FROM inv.StockSettings WHERE CompanyId = @CompanyId", new { CompanyId = companyId }, ct)).ConfigureAwait(false) ?? 180;

    public async Task<IReadOnlyList<AgingBucketDto>> BucketsAsync(int companyId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<AgingBucketDto>(session.Proc("inv.usp_AgingBucket_Get", new { CompanyId = companyId }, ct, commandTimeout: 300)).ConfigureAwait(false)).ToList();

    public Task<IReadOnlyList<AgingBucketDto>> SaveBucketsAsync(int companyId, IReadOnlyList<AgingBucketInput> buckets, int userId, CancellationToken ct)
    {
        var table = Tvp.Create(("FromDays", typeof(short)), ("DepreciationPct", typeof(decimal)));
        foreach (var b in buckets)
        {
            table.AddRow(b.FromDays, b.DepreciationPct);
        }

        return Translated<IReadOnlyList<AgingBucketDto>>(async () => (await session.Connection.QueryAsync<AgingBucketDto>(session.Proc("inv.usp_AgingBucket_Save", new
        {
            CompanyId = companyId, Buckets = table.AsTableValuedParameter("inv.tt_AgingBucket"), UserId = userId,
        }, ct, commandTimeout: 300)).ConfigureAwait(false)).ToList());
    }

    public Task<int> CreateProposalAsync(int companyId, int warehouseId, DateOnly atDate, IReadOnlyList<DepreciationProposalLineInput> lines, int userId,
        CancellationToken ct)
    {
        var table = Tvp.Create(("RowNo", typeof(int)), ("ItemVariantId", typeof(int)), ("LotId", typeof(int)), ("FromDays", typeof(short)),
            ("Qty", typeof(decimal)), ("Value", typeof(decimal)), ("Percent", typeof(decimal)), ("Amount", typeof(decimal)),
            ("Reason", typeof(string)));
        var row = 0;
        foreach (var l in lines)
        {
            table.AddRow(++row, l.ItemVariantId, l.LotId, l.FromDays, l.Qty, l.Value, l.Percent, l.Amount, l.Reason);
        }

        return Translated(() => session.Connection.QuerySingleAsync<int>(session.Proc("inv.usp_DepreciationProposal_Create", new
        {
            CompanyId = companyId, WarehouseId = warehouseId, AtDate = Date(atDate), Lines = table.AsTableValuedParameter("inv.tt_DepreciationProposalLine"),
            UserId = userId,
        }, ct, commandTimeout: 300)));
    }

    public async Task<IReadOnlyList<DepreciationProposalHead>> ProposalsAsync(int companyId, int? warehouseId, byte? status, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("inv.usp_DepreciationProposal_Get", new
        {
            CompanyId = companyId, WarehouseId = warehouseId, Status = status,
        }, ct, commandTimeout: 300)).ConfigureAwait(false);
        return (await grid.ReadAsync<DepreciationProposalHead>().ConfigureAwait(false)).ToList();
    }

    public async Task<(DepreciationProposalHead? Head, IReadOnlyList<DepreciationProposalLineRow> Lines)> ProposalAsync(int companyId, int id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("inv.usp_DepreciationProposal_Get", new { CompanyId = companyId, Id = id }, ct, commandTimeout: 300))
            .ConfigureAwait(false);
        var head = await grid.ReadSingleOrDefaultAsync<DepreciationProposalHead>().ConfigureAwait(false);
        var lines = (await grid.ReadAsync<DepreciationProposalLineRow>().ConfigureAwait(false)).ToList();
        return (head, lines);
    }

    public Task DecideProposalAsync(int companyId, int id, bool approve, byte[] rowVersion, int userId, CancellationToken ct) =>
        Translated(() => session.Connection.ExecuteAsync(session.Proc("inv.usp_DepreciationProposal_Decide", new
        {
            CompanyId = companyId, Id = id, Approve = approve, RowVersion = rowVersion, UserId = userId,
        }, ct, commandTimeout: 300)));

    public async Task<IReadOnlyList<StockBelowMinCandidate>> BelowMinAsync(int companyId, int? warehouseId, int? itemVariantId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<StockBelowMinCandidate>(session.Proc("inv.usp_StockBelowMin_Report", new
        {
            CompanyId = companyId, WarehouseId = warehouseId, ItemVariantId = itemVariantId,
        }, ct, commandTimeout: 300)).ConfigureAwait(false)).ToList();

    public async Task<IReadOnlyList<StockRotationSource>> RotationAsync(int companyId, DateOnly from, DateOnly to, int? warehouseId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<StockRotationSource>(session.Proc("inv.usp_StockRotation_Report", new
        {
            CompanyId = companyId, From = Date(from), To = Date(to), WarehouseId = warehouseId,
        }, ct, commandTimeout: 300)).ConfigureAwait(false)).ToList();
}
