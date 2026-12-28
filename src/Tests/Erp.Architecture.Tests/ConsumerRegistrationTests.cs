using System.Text.RegularExpressions;
using Erp.Core.Contracts;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Contracts.Accounting;

namespace Erp.Architecture.Tests;

/// <summary>
/// Un consumator scris, dar neinregistrat in Worker nu primeste niciun mesaj si nimic nu o spune: testele modulului il creeaza direct, iar mesajul fara
/// consumatori se marcheaza procesat (02.01, 4.5). Se citeste sursa Worker-ului, fiindca el nu porneste fara baza de date.
/// </summary>
public sealed partial class ConsumerRegistrationTests
{
    [GeneratedRegex(@"^\s*builder\.Services\.AddIntegrationEventHandler<(?<event>[\w.]+), (?<handler>[\w.]+)>\(", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex Registration();

    [GeneratedRegex(@"'(?<name>[A-Z][A-Za-z]+)'", RegexOptions.CultureInvariant)]
    private static partial Regex QuotedName();

    [Fact]
    public void Every_event_consumer_is_registered_once_in_the_worker()
    {
        var source = File.ReadAllText(Path.Combine(TodaySourceTests.RepositoryRoot(), "src", "Worker", "Erp.Worker", "Program.cs"));
        var registered = Registration().Matches(source).Select(m => $"{m.Groups["event"].Value} -> {m.Groups["handler"].Value}").ToList();
        Assert.Equal(registered.Distinct(), registered);

        var written = LicenseActivationTests.Consumers
            .SelectMany(handler => handler.GetInterfaces()
                .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IIntegrationEventHandler<>))
                .Select(i => $"{i.GetGenericArguments()[0].FullName} -> {handler.FullName}"))
            .ToList();
        Assert.True(written.Count > 90, $"numai {written.Count} consumatori");
        Assert.Empty(written.Except(registered).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Un eveniment contat pe care Finantele nu-l stiu nu se vede in tranzit: luna s-ar inchide inaintea notei lui (C3 3.3). Evenimentele cu model propriu sunt
    /// in seed-urile modelelor de contare; celelalte, in lista din fin.fn_PostingInTransit.
    /// </summary>
    [Fact]
    public void Every_event_posted_by_a_consumer_is_seen_in_transit_when_a_month_is_closed()
    {
        var modules = Path.Combine(TodaySourceTests.RepositoryRoot(), "src", "Modules");
        var database = Path.Combine(modules, "Finance", "Erp.Finance.Infrastructure", "Database");
        var known = Directory.EnumerateFiles(modules, "*PostingModels.sql", SearchOption.AllDirectories)
            .Where(f => f.Contains($"{Path.DirectorySeparatorChar}Seed{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Append(Path.Combine(database, "Programmability", "Functions", "fin.fn_PostingInTransit.sql"))
            .SelectMany(f => QuotedName().Matches(File.ReadAllText(f)).Select(m => m.Groups["name"].Value))
            .ToHashSet(StringComparer.Ordinal);

        var posted = LicenseActivationTests.Consumers
            .Where(handler => handler.GetConstructors().SelectMany(c => c.GetParameters())
                .Any(p => p.ParameterType == typeof(IEventAccountingPort) || p.ParameterType == typeof(PostingService)))
            .SelectMany(handler => handler.GetInterfaces()
                .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IIntegrationEventHandler<>))
                .Select(i => i.GetGenericArguments()[0].Name))
            // Redeschiderea lunii nu are nota ei: consumatorul reia numai randurile din „De contat”.
            .Where(name => name != nameof(Erp.Finance.Contracts.Periods.PerioadaContabilaRedeschisa))
            .Distinct().ToList();
        Assert.True(posted.Count > 35, $"numai {posted.Count} evenimente contate");
        Assert.Empty(posted.Where(name => !known.Contains(name)).Order(StringComparer.Ordinal));
    }
}
