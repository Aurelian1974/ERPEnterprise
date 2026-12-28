using System.Reflection;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure.Licensing;

namespace Erp.Architecture.Tests;

/// <summary>
/// Pornirea cu licenta partiala (02.01-A6; N4.4), partea din fundal: consumatorii outbox-ului si joburile Worker-ului din fiecare modul
/// tin de modulul lor de licenta (N4.1, N4.2), deci cu o licenta Core + Finance numai cele din Core si Finance raman active. Partea HTTP
/// (endpoint-urile si meniul) e in Erp.Core.Tests, CoreApiTests.
/// </summary>
public sealed class LicenseActivationTests
{
    private static readonly Assembly[] Infrastructure = Directory.EnumerateFiles(AppContext.BaseDirectory, "Erp.*.Infrastructure.dll")
        .Select(path => AssemblyName.GetAssemblyName(path))
        .Where(name => name.Name!.Split('.').Length == 3)
        .Select(Assembly.Load)
        .ToArray();

    private static string ModuleOf(Type type) => type.Assembly.GetName().Name!.Split('.')[1];

    internal static IEnumerable<Type> Consumers => Infrastructure.SelectMany(a => a.GetTypes())
        .Where(t => t is { IsClass: true, IsAbstract: false }
            && t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IIntegrationEventHandler<>)));

    // Joburile Hangfire ale modulelor isi declara identificatorul jobului recurent in JobId (sau SendJobId / StatusJobId ...).
    private static IEnumerable<Type> Jobs => Infrastructure.SelectMany(a => a.GetTypes())
        .Where(t => t is { IsClass: true, IsAbstract: false }
            && t.GetFields(BindingFlags.Public | BindingFlags.Static).Any(f => f.Name.EndsWith("JobId", StringComparison.Ordinal)));

    [Fact]
    public void Every_background_consumer_and_job_belongs_to_the_license_module_of_its_assembly()
    {
        var wrong = Consumers.Concat(Jobs)
            .Where(t => !string.Equals(LicensedModule.Of(t), ModuleOf(t), StringComparison.Ordinal))
            .Select(t => $"{t.FullName}: {LicensedModule.Of(t)} în loc de {ModuleOf(t)}")
            .ToList();

        Assert.True(wrong.Count == 0, "Cod din fundal legat de alt modul de licență:" + Environment.NewLine + string.Join(Environment.NewLine, wrong));
    }

    [Fact]
    [Trait("Criteriu", "02.01-A6")]
    public void With_a_partial_license_only_the_consumers_and_jobs_of_the_licensed_modules_are_active()
    {
        var license = new PartialLicense("Core", "Finance");
        var all = Consumers.Concat(Jobs).Distinct().ToList();
        Assert.Contains(all, t => ModuleOf(t) == "Sales");
        Assert.Contains(all, t => ModuleOf(t) == "Finance");

        Assert.All(all, t => Assert.Equal(ModuleOf(t) is "Core" or "Finance", LicensedModule.IsActive(license, t)));
    }

    private sealed class PartialLicense(params string[] modules) : ILicenseInfo
    {
        public bool HasLicense => true;

        public bool IsModuleActive(string moduleCode) => modules.Contains(moduleCode, StringComparer.Ordinal);

        public IReadOnlyCollection<string> ActiveModules => modules;

        public bool IsFiscalCodeLicensed(string fiscalCode) => true;

        public bool IsCompanyLicensed(int companyId) => true;

        public int? GetLimit(string limitCode) => null;

        public DateOnly? ValidUntil => null;

        public DateOnly? UpdatesUntil => null;

        public bool ClockBehind => false;

        public string? CustomerName => null;

        public LicenseState State => LicenseState.Valid;
    }
}
