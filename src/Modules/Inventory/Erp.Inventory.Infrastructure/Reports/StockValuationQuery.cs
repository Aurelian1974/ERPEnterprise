using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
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

        var table = Tvp.Create(("WarehouseId", typeof(int)), ("DepotId", typeof(int)), ("ItemVariantId", typeof(int)), ("LotId", typeof(int)));
        foreach (var (warehouseId, variantId) in keys.Distinct())
        {
            table.AddRow(warehouseId, null, variantId, null);
        }

        return (await session.Connection.QueryAsync<StockUnitCostDto>(session.Proc("inv.usp_StockValuation_UnitCosts", new
        {
            CompanyId = companyId, Keys = table.AsTableValuedParameter("inv.tt_CostKey"),
        }, ct)).ConfigureAwait(false)).ToList();
    }
}
