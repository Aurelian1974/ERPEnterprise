using Erp.Core.Contracts;

namespace Erp.FixedAssets.Tests;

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

    public bool HasPermission(string permission, DimensionRef? scope = null) => IsAuthenticated && Permissions.Contains(permission);
}

/// <summary>Licenta in teste: Nucleul, Finantele si Mijloacele fixe active.</summary>
public sealed class FakeLicense : ILicenseInfo
{
    public HashSet<string> Modules { get; } = new(StringComparer.Ordinal) { "Core", "Finance", "FixedAssets" };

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
