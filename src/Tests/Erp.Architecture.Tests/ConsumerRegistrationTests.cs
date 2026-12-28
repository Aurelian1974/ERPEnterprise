using System.Text.RegularExpressions;
using Erp.Core.Contracts;

namespace Erp.Architecture.Tests;

/// <summary>
/// Un consumator scris, dar neinregistrat in Worker nu primeste niciun mesaj si nimic nu o spune: testele modulului il creeaza direct, iar mesajul fara
/// consumatori se marcheaza procesat (02.01, 4.5). Se citeste sursa Worker-ului, fiindca el nu porneste fara baza de date.
/// </summary>
public sealed partial class ConsumerRegistrationTests
{
    // Lipsurile gasite la scrierea testului, pana la reparatia lor (R266 din RAMASE-GENERALE.md): notele contabile ale acestor evenimente nu se fac.
    private static readonly string[] Missing =
    [
        "Erp.Finance.Contracts.Settlement.EfectComercialModificat -> Erp.Finance.Infrastructure.Events.PostEvents",
        "Erp.Finance.Contracts.Settlement.ReevaluareValutaraStornata -> Erp.Finance.Infrastructure.Events.PostEvents",
        "Erp.Finance.Contracts.Settlement.ReevaluareValutaraValidata -> Erp.Finance.Infrastructure.Events.PostEvents",
        "Erp.Finance.Contracts.Treasury.DocumentTrezorerieStornat -> Erp.Finance.Infrastructure.Events.PostEvents",
        "Erp.Sales.Contracts.ReturClientReceptionat -> Erp.Sales.Infrastructure.DeliveryNotes.PostDeliveryEvents",
    ];

    [GeneratedRegex(@"^\s*builder\.Services\.AddIntegrationEventHandler<(?<event>[\w.]+), (?<handler>[\w.]+)>\(", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex Registration();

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
        // Si o lipsa reparata iese din lista de mai sus.
        Assert.Equal(Missing, written.Except(registered).Order(StringComparer.Ordinal));
    }
}
