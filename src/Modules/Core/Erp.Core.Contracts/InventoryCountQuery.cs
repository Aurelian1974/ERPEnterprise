namespace Erp.Core.Contracts;

/// <summary>
/// Portul de citire al inventarelor (02.05, S6 6): WMS si POS afla daca o cheie e inghetata de un inventar in numarare si ce inventare sunt
/// deschise. Implementat de Erp.Inventory; fara Stocuri licentiat nu ingheata nimic.
/// </summary>
public interface IInventoryCountQuery
{
    Task<bool> IsKeyFrozenAsync(int warehouseId, int itemVariantId, CancellationToken ct);

    Task<IReadOnlyList<OpenCountDto>> GetOpenCountsAsync(int companyId, int? warehouseId, CancellationToken ct);
}

public enum InventoryCountType : byte
{
    Annual = 1,
    Periodic = 2,
    Handover = 3,
    Unannounced = 4,
    Event = 5,
}

public enum CountFreezeMode : byte
{
    Warehouse = 1,
    ScopeItems = 2,
    None = 3,
}

public enum InventoryCountStatus : byte
{
    Draft = 1,
    Counting = 2,
    CountingClosed = 3,
    Settled = 4,
    Finalized = 5,
    Cancelled = 6,
}

/// <summary>Un inventar deschis (ciorna, in numarare, numarare inchisa sau diferente stabilite).</summary>
public sealed record OpenCountDto(long InventoryCountId, string Number, int WarehouseId, InventoryCountType Type, DateTime? ReferenceAt, CountFreezeMode FreezeMode,
    InventoryCountStatus Status);

/// <summary>Portul fara Stocuri licentiat: nimic inghetat, niciun inventar.</summary>
public sealed class NoInventoryCountQuery : IInventoryCountQuery
{
    public Task<bool> IsKeyFrozenAsync(int warehouseId, int itemVariantId, CancellationToken ct) => Task.FromResult(false);

    public Task<IReadOnlyList<OpenCountDto>> GetOpenCountsAsync(int companyId, int? warehouseId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<OpenCountDto>>([]);
}
