using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Inventory.Infrastructure.Movements;

namespace Erp.Inventory.Infrastructure.Reports;

/// <summary>Costul unitar curent pentru Vanzari (inv.usp_StockValuation_UnitCosts): portul de citire al Nucleului, IStockValuationQuery.</summary>
public sealed class StockValuationQuery(IDbSession session) : IStockValuationQuery
{
    public async Task<IReadOnlyList<StockUnitCostDto>> GetUnitCostsAsync(int companyId, IReadOnlyCollection<(int WarehouseId, int ItemVariantId)> keys,
        DateOnly onDate, CancellationToken ct)
    {
        if (keys.Count == 0)
        {
            return [];
        }

        var table = StockMovementStore.Table(("WarehouseId", typeof(int)), ("DepotId", typeof(int)), ("ItemVariantId", typeof(int)), ("LotId", typeof(int)));
        foreach (var (warehouseId, variantId) in keys.Distinct())
        {
            table.Rows.Add(warehouseId, DBNull.Value, variantId, DBNull.Value);
        }

        return (await session.Connection.QueryAsync<StockUnitCostDto>(new CommandDefinition("inv.usp_StockValuation_UnitCosts", new
        {
            CompanyId = companyId, Keys = table.AsTableValuedParameter("inv.tt_CostKey"),
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false)).ToList();
    }
}
