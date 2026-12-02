using System.Collections.Concurrent;
using Erp.Core.Contracts;
using Erp.Inventory.Contracts;

namespace Erp.Purchasing.Tests;

/// <summary>Contextul cererii in teste: utilizatorul, firma curenta si permisiunile.</summary>
public sealed class FakeContext : ICurrentContext
{
    public bool IsAuthenticated { get; set; } = true;

    public int UserId { get; set; } = 1;

    public int CompanyId { get; set; } = 1;

    public Guid CorrelationId { get; set; } = Guid.NewGuid();

    public string? IdempotencyKey { get; set; }

    public string? IpAddress { get; set; } = "127.0.0.1";

    public HashSet<string> Permissions { get; } = new(StringComparer.Ordinal);

    /// <summary>Valorile de dimensiune (gestiuni) la care utilizatorul nu are acces (DimensionScope); restul sunt permise.</summary>
    public HashSet<int> DeniedDimensionValues { get; } = [];

    public bool HasPermission(string permission, DimensionRef? scope = null) =>
        IsAuthenticated && Permissions.Contains(permission) && (scope is null || !DeniedDimensionValues.Contains(scope.DimensionValueId));
}

/// <summary>Licenta in teste: modulele Core, Purchasing, Inventory si Finance active.</summary>
public sealed class FakeLicense : ILicenseInfo
{
    public HashSet<string> Modules { get; } = new(StringComparer.Ordinal) { "Core", "Purchasing", "Inventory", "Finance" };

    public bool HasLicense => true;

    public bool IsModuleActive(string moduleCode) => Modules.Contains(moduleCode);

    public IReadOnlyCollection<string> ActiveModules => Modules;

    public bool IsFiscalCodeLicensed(string fiscalCode) => true;

    public bool IsCompanyLicensed(int companyId) => true;

    public int? GetLimit(string limitCode) => null;

    public DateOnly? ValidUntil => new(2099, 12, 31);

    public DateOnly? UpdatesUntil => null;

    public bool ClockBehind => false;

    public string? CustomerName => "Grupul Exemplu";

    public LicenseState State => LicenseState.Valid;
}

/// <summary>
/// Gestiunile Stocurilor in testele Achizitiilor: modulul Stocuri nu e inregistrat aici, deci IWarehouseLookup e inlocuit cu o lista in memorie
/// (comanda cere doar existenta, firma, activitatea si blocarea gestiunii). Registrul e static: fiecare cerere isi face containerul ei.
/// </summary>
public sealed class FakeWarehouseLookup : IWarehouseLookup
{
    private static readonly ConcurrentDictionary<int, WarehouseDto> Warehouses = new();
    private static int next = 9000;

    public static int Add(int companyId, bool isBlocked = false, bool isActive = true)
    {
        var id = Interlocked.Increment(ref next);
        Warehouses[id] = new WarehouseDto(id, companyId, "G" + id, "Gestiune " + id, WarehouseKind.Depot, ValuationBasis.Cost, null, null, id, NegativeStockPolicy.Blocked, isBlocked, isActive);
        return id;
    }

    public Task<WarehouseDto?> GetAsync(int warehouseId, CancellationToken ct) => Task.FromResult(Warehouses.TryGetValue(warehouseId, out var w) ? w : null);

    public Task<IReadOnlyList<WarehouseDto>> ListForUserAsync(int companyId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<WarehouseDto>>([.. Warehouses.Values.Where(w => w.CompanyId == companyId && w.IsActive)]);

    public Task<int?> GetKeeperEmployeeIdAsync(int warehouseId, DateOnly onDate, CancellationToken ct) => Task.FromResult<int?>(null);

    public Task<StockKeepingLevel> GetLevelAsync(int locationId, CancellationToken ct) => throw new NotSupportedException();

    public Task<DepotDto?> GetDepotAsync(int depotId, CancellationToken ct) => Task.FromResult<DepotDto?>(null);

    public Task<int?> ProposeWarehouseAsync(int depotId, int itemVariantId, CancellationToken ct) => Task.FromResult<int?>(null);
}
