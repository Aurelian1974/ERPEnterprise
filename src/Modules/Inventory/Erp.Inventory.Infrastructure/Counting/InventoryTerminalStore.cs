using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Inventory.Application.Counting;
using Erp.Inventory.Domain;

namespace Erp.Inventory.Infrastructure.Counting;

/// <summary>Terminalele si rapoartele inventarului (02.05, S6 6, 10): inventarul dupa Uid, codurile scanate, situatia inventarelor, precizia stocului.</summary>
public sealed class InventoryTerminalStore(IDbSession session) : IInventoryTerminalStore
{
    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    public Task<long?> FindByUidAsync(int companyId, Guid uid, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<long?>(Command("inv.usp_InventoryCount_FindByUid", new { CompanyId = companyId, Uid = uid }, ct));

    public async Task<IReadOnlyList<ResolvedCode>> ResolveCodesAsync(int companyId, IReadOnlyCollection<string> codes, CancellationToken ct)
    {
        var table = new DataTable();
        table.Columns.Add("Code", typeof(string));
        foreach (var code in codes.Where(c => c.Length <= 50))
        {
            table.Rows.Add(code);
        }

        return (await session.Connection.QueryAsync<ResolvedCode>(Command("inv.usp_InventoryCode_Resolve",
            new { CompanyId = companyId, Codes = table.AsTableValuedParameter("inv.tt_Code") }, ct)).ConfigureAwait(false)).ToList();
    }

    public async Task<IReadOnlyList<InventoryStatusRowDto>> StatusReportAsync(int companyId, int year, CancellationToken ct) =>
        (await session.Connection.QueryAsync<StatusRow>(Command("inv.usp_InventoryCount_StatusReport", new { CompanyId = companyId, Year = year }, ct))
            .ConfigureAwait(false))
        .Select(r => new InventoryStatusRowDto(r.WarehouseId, r.WarehouseCode, r.WarehouseName, r.WarehouseKind, r.LastCountId, r.LastNumber, r.LastReferenceAt,
            (InventoryCountType?)r.LastCountType, Quantity.Format(r.LastPlusValue), Quantity.Format(r.LastMinusValue), r.CountsInYear, r.OpenCounts)
        {
            WarehouseDimensionId = r.WarehouseDimensionId,
        })
        .ToList();

    public async Task<IReadOnlyList<StockAccuracyRowDto>> AccuracyAsync(int companyId, DateOnly from, DateOnly to, int? warehouseId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<AccuracyRow>(Command("inv.usp_InventoryCount_Accuracy", new
        {
            CompanyId = companyId, From = from.ToDateTime(TimeOnly.MinValue), To = to.ToDateTime(TimeOnly.MinValue), WarehouseId = warehouseId,
        }, ct)).ConfigureAwait(false))
        .Select(r => new StockAccuracyRowDto(r.WarehouseId, r.WarehouseCode, DateOnly.FromDateTime(r.Month), r.Counts, r.KeyLines, r.ExactLines,
            Quantity.Format(r.AccuracyPct), Quantity.Format(r.AbsDiffValue), Quantity.Format(r.NetDiffValue))
        {
            WarehouseDimensionId = r.WarehouseDimensionId,
        })
        .ToList();

    private sealed record StatusRow(int WarehouseId, string WarehouseCode, string WarehouseName, byte WarehouseKind, int WarehouseDimensionId, long? LastCountId,
        string? LastNumber, DateTime? LastReferenceAt, byte? LastCountType, decimal LastPlusValue, decimal LastMinusValue, int CountsInYear, int OpenCounts);

    private sealed record AccuracyRow(int WarehouseId, string WarehouseCode, int WarehouseDimensionId, DateTime Month, int Counts, int KeyLines, int ExactLines,
        decimal AccuracyPct, decimal AbsDiffValue, decimal NetDiffValue);
}
