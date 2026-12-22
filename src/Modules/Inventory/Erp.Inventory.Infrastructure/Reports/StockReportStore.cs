using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Inventory.Application.Reports;
using Erp.Inventory.Contracts;

namespace Erp.Inventory.Infrastructure.Reports;

/// <summary>Rapoartele de stoc si soldurile lunare (02.05, S7 3.1, 3.2), prin procedurile inv.usp_StockAtDate_Get, _StockInterval_Report, _StockCard_Get.</summary>
public sealed class StockReportStore(IDbSession session) : IStockReportStore
{
    public async Task<IReadOnlyList<StockAtDateRow>> AtDateAsync(int companyId, DateOnly atDate, int? warehouseId, int? itemVariantId, bool byLot,
        bool includeCustody, CancellationToken ct) =>
        (await session.Connection.QueryAsync<AtDateRow>(session.Proc("inv.usp_StockAtDate_Get", new
        {
            CompanyId = companyId, AtDate = atDate, WarehouseId = warehouseId, ItemVariantId = itemVariantId, ByLot = byLot, IncludeCustody = includeCustody,
        }, ct, commandTimeout: 300)).ConfigureAwait(false))
        .Select(r => new StockAtDateRow(r.WarehouseId, r.WarehouseCode, r.WarehouseName, r.WarehouseDimensionId, r.ItemVariantId, r.VariantCode, r.VariantName,
            r.BaseUomCode, r.LotId, r.LotCode, r.ExpiryDate, (ValuationMethod?)r.ValuationMethod, r.Qty, r.Value))
        .ToList();

    public async Task<IReadOnlyList<StockIntervalRow>> IntervalAsync(int companyId, DateOnly from, DateOnly to, int? warehouseId, int? itemVariantId, byte level,
        bool includeCustody, CancellationToken ct) =>
        (await session.Connection.QueryAsync<StockIntervalRow>(session.Proc("inv.usp_StockInterval_Report", new
        {
            CompanyId = companyId, From = from, To = to, WarehouseId = warehouseId, ItemVariantId = itemVariantId, Level = level,
            IncludeCustody = includeCustody,
        }, ct, commandTimeout: 300)).ConfigureAwait(false)).ToList();

    public async Task<(StockCardHead? Head, IReadOnlyList<StockCardRow> Rows)> CardAsync(int companyId, int warehouseId, int itemVariantId, DateOnly from,
        DateOnly to, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("inv.usp_StockCard_Get", new
        {
            CompanyId = companyId, WarehouseId = warehouseId, ItemVariantId = itemVariantId, From = from, To = to,
        }, ct, commandTimeout: 300)).ConfigureAwait(false);
        var head = await grid.ReadSingleOrDefaultAsync<StockCardHead>().ConfigureAwait(false);
        var rows = (await grid.ReadAsync<CardRow>().ConfigureAwait(false))
            .Select(r => new StockCardRow(r.MovementId, r.AdjustmentId, r.RowDate, r.MovementTypeCode, r.SourceModule, r.SourceDocumentType,
                r.SourceDocumentId, r.SourceDocumentNumber, r.PartnerName, r.CounterWarehouseCode, r.LotCode, r.SerialNo, r.QtyIn, r.QtyOut, r.UnitCost, r.Value,
                r.BalanceQty, r.BalanceValue))
            .ToList();
        return (head, rows);
    }

    public async Task<IReadOnlyList<MonthlyBalanceBuiltDto>> RefreshAsync(int companyId, DateOnly? periodEnd, int userId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<(DateOnly PeriodEnd, int Rows)>(session.Proc("inv.usp_StockMonthlyBalance_Refresh", new
        {
            CompanyId = companyId, PeriodEnd = periodEnd, UserId = userId,
        }, ct, commandTimeout: 300)).ConfigureAwait(false))
        .Select(r => new MonthlyBalanceBuiltDto(r.PeriodEnd, r.Rows)).ToList();

    public Task<int> InvalidateAsync(int companyId, DateOnly fromDate, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(session.Proc("inv.usp_StockMonthlyBalance_Invalidate", new { CompanyId = companyId, FromDate = fromDate }, ct, commandTimeout: 300));

    private sealed record AtDateRow(int WarehouseId, string WarehouseCode, string WarehouseName, int WarehouseDimensionId, int ItemVariantId, string VariantCode,
        string VariantName, string? BaseUomCode, int? LotId, string? LotCode, DateOnly? ExpiryDate, byte? ValuationMethod, decimal Qty, decimal Value);

    private sealed record CardRow(long? MovementId, long? AdjustmentId, DateOnly RowDate, string MovementTypeCode, string? SourceModule, string? SourceDocumentType,
        long? SourceDocumentId, string? SourceDocumentNumber, string? PartnerName, string? CounterWarehouseCode, string? LotCode, string? SerialNo, decimal QtyIn,
        decimal QtyOut, decimal? UnitCost, decimal Value, decimal BalanceQty, decimal BalanceValue);
}
