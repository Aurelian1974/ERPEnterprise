namespace Erp.Core.Contracts;

/// <summary>Costul unitar curent al unei variante intr-o gestiune, pe UM de baza, in lei.</summary>
public sealed record StockUnitCostDto(int WarehouseId, int ItemVariantId, decimal UnitCost);

/// <summary>
/// Costul unitar pentru verificarile de marja ale Vanzarilor (02.03, V2 3.9; 02.05, S3): costul mediu al stocului din gestiune, altfel media variantei in
/// firma, altfel costul standard. Variantele fara niciun cost lipsesc din raspuns (cost necunoscut: verificarea se sare).
/// </summary>
public interface IStockValuationQuery
{
    Task<IReadOnlyList<StockUnitCostDto>> GetUnitCostsAsync(int companyId, IReadOnlyCollection<(int WarehouseId, int ItemVariantId)> keys, DateOnly onDate,
        CancellationToken ct);
}

/// <summary>Portul fara Stocuri licentiat: niciun cost.</summary>
public sealed class NoStockValuationQuery : IStockValuationQuery
{
    public Task<IReadOnlyList<StockUnitCostDto>> GetUnitCostsAsync(int companyId, IReadOnlyCollection<(int WarehouseId, int ItemVariantId)> keys, DateOnly onDate,
        CancellationToken ct) => Task.FromResult<IReadOnlyList<StockUnitCostDto>>([]);
}
