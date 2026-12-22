using System.Collections.Concurrent;
using Erp.Core.Contracts;
using Erp.Inventory.Contracts;

namespace Erp.Sales.Tests;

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

/// <summary>Licenta in teste: modulele Core, Sales, Inventory, Finance si Purchasing active.</summary>
public sealed class FakeLicense : ILicenseInfo
{
    public HashSet<string> Modules { get; } = new(StringComparer.Ordinal) { "Core", "Sales", "Inventory", "Finance", "Purchasing" };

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
/// Gestiunile Stocurilor in testele Vanzarilor: modulul Stocuri nu e inregistrat aici, deci IWarehouseLookup e inlocuit cu o lista in memorie
/// (setarile cer doar existenta, firma si activitatea gestiunii). Registrul e static: fiecare cerere isi face containerul ei.
/// </summary>
public sealed class FakeWarehouseLookup : IWarehouseLookup
{
    private static ConcurrentDictionary<int, WarehouseDto> Warehouses => PerTestClass.Get<ConcurrentDictionary<int, WarehouseDto>>(typeof(FakeWarehouseLookup));
    private static int next = 9000;

    public static int Add(int companyId, bool isBlocked = false, bool isActive = true)
    {
        var id = Interlocked.Increment(ref next);
        Warehouses[id] = new WarehouseDto(id, companyId, "G" + id, "Gestiune " + id, WarehouseKind.Depot, ValuationBasis.Cost, null, null, id, NegativeStockPolicy.Blocked, isBlocked, isActive);
        return id;
    }

    /// <summary>O gestiune de marfa cu gestiunea ei de retur (V6 3.1): intoarce (gestiunea, gestiunea de retur).</summary>
    public static (int WarehouseId, int ReturnWarehouseId) AddWithReturn(int companyId)
    {
        var returns = Add(companyId);
        var id = Interlocked.Increment(ref next);
        Warehouses[id] = new WarehouseDto(id, companyId, "G" + id, "Gestiune " + id, WarehouseKind.Depot, ValuationBasis.Cost, null, null, id,
            NegativeStockPolicy.Blocked, false, true, ReturnWarehouseId: returns);
        return (id, returns);
    }

    /// <summary>O gestiune de ambalaje SGR (S1, destinatia 3), in care intra returul de ambalaje goale (V6 3.7).</summary>
    public static int AddPackaging(int companyId)
    {
        var id = Interlocked.Increment(ref next);
        Warehouses[id] = new WarehouseDto(id, companyId, "G" + id, "Ambalaje SGR " + id, WarehouseKind.Depot, ValuationBasis.Cost, null, null, id,
            NegativeStockPolicy.Blocked, false, true, Purpose: (byte)WarehousePurpose.DepositPackaging);
        return id;
    }

    /// <summary>O gestiune cu tipul, tertul (gestiunea la client) si modul dispozitiei de livrare date.</summary>
    public static int Add(int companyId, WarehouseKind kind, int? thirdPartyId = null, byte deliveryOrderMode = 1)
    {
        var id = Interlocked.Increment(ref next);
        Warehouses[id] = new WarehouseDto(id, companyId, "G" + id, "Gestiune " + id, kind, ValuationBasis.Cost, null, thirdPartyId, id, NegativeStockPolicy.Blocked,
            false, true, deliveryOrderMode);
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

/// <summary>Soldurile clientilor din F3, fixate de teste (Finantele nu sunt in containerul testelor vanzarilor).</summary>
public sealed class FakePartnerBalances : Erp.Finance.Contracts.Settlement.IPartnerBalanceQueries
{
    private static ConcurrentDictionary<(int CompanyId, int PartnerId), (decimal Balance, decimal Overdue, int Days)> Balances => PerTestClass.Get<ConcurrentDictionary<(int CompanyId, int PartnerId), (decimal Balance, decimal Overdue, int Days)>>(typeof(FakePartnerBalances));

    public static void Set(int companyId, int partnerId, decimal balanceRon, decimal overdueRon = 0m, int maxOverdueDays = 0) =>
        Balances[(companyId, partnerId)] = (balanceRon, overdueRon, maxOverdueDays);

    /// <summary>Golit la fiecare test: Id-urile partenerilor se repeta intre bazele claselor, iar un sold restant ramas ar bloca livrarea altui test.</summary>
    public static void Reset() => Balances.Clear();

    public Task<IReadOnlyList<Erp.Finance.Contracts.Settlement.PartnerBalanceDto>> GetBalanceAsync(int companyId, int partnerId,
        Erp.Finance.Contracts.Settlement.PartnerRole? role, DateOnly asOf, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Erp.Finance.Contracts.Settlement.PartnerBalanceDto>>(Balances.TryGetValue((companyId, partnerId), out var b)
            ? [new(companyId, partnerId, Erp.Finance.Contracts.Settlement.PartnerRole.Customer, "RON", b.Balance, b.Balance, b.Overdue, b.Days, 0m, asOf)]
            : []);

    public Task<IReadOnlyList<Erp.Finance.Contracts.Settlement.OpenItemDto>> GetOpenItemsAsync(int companyId, int partnerId,
        Erp.Finance.Contracts.Settlement.PartnerRole role, CancellationToken ct) => Task.FromResult<IReadOnlyList<Erp.Finance.Contracts.Settlement.OpenItemDto>>([]);
}

/// <summary>
/// Starea dublurilor statice, cate una pe clasa de teste: clasele ruleaza in paralel, fiecare pe baza ei, iar Id-urile (linii, parteneri,
/// variante) se repeta intre baze. Clasa curenta vine din TestContext, care curge si in codul apelat din test (handler-e, consumatori).
/// </summary>
internal static class PerTestClass
{
    private static readonly ConcurrentDictionary<(string TestClass, Type Owner, string Member, Type Type), object> Values = new();

    /// <summary>Starea membrului apelant al dublurii date, pentru clasa de teste curenta.</summary>
    public static T Get<T>(Type owner, [System.Runtime.CompilerServices.CallerMemberName] string member = "")
        where T : class, new()
    {
        var testClass = TestContext.Current.TestClass?.TestClassName
            ?? throw new InvalidOperationException("Dublurile statice se folosesc numai dintr-un test: in afara lui nu se stie a carei clase e starea.");
        return (T)Values.GetOrAdd((testClass, owner, member, typeof(T)), _ => new T());
    }
}
