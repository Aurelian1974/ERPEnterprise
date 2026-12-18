using System.Text.RegularExpressions;

namespace Erp.Architecture.Tests;

/// <summary>
/// NET-22: consumatorii de evenimente lucreaza in tranzactia dispecerului si o cer explicit (<c>session.RequireTransaction()</c>) inainte de prima
/// scriere, ca un apel fara tranzactie (de exemplu dintr-o comanda sau dintr-un test) sa fie o eroare, nu o scriere partiala. Se citesc sursele:
/// fiecare <c>HandleAsync</c> al unei clase care implementeaza <c>IIntegrationEventHandler&lt;T&gt;</c> cere tranzactia, direct sau printr-o metoda
/// a aceleiasi clase care o cere. Hotarat de Aurelian la R100 (18.12.2026), in locul unei garantii numai in dispecer.
/// </summary>
public sealed partial class ConsumerTransactionTests
{
    // Consumatorii care nu scriu in baza, cu motivul.
    private static readonly Dictionary<string, string> Allowed = new(StringComparer.Ordinal)
    {
        ["ReloadLicenseOnUpdate"] = "cere numai reincarcarea licentei din memoria procesului",
    };

    [GeneratedRegex(@"\bclass\s+(?<name>\w+)[^{;]*?\bIIntegrationEventHandler<", RegexOptions.CultureInvariant)]
    private static partial Regex ConsumerClass();

    // Un membru al clasei incepe la indentarea de 4 spatii: atribut, comentariu de documentare sau modificator.
    [GeneratedRegex(@"\n    (?=\[|///|public\b|private\b|internal\b|protected\b|static\b)", RegexOptions.CultureInvariant)]
    private static partial Regex MemberStart();

    [GeneratedRegex(@"\bTask\s+HandleAsync\(", RegexOptions.CultureInvariant)]
    private static partial Regex HandlerDeclaration();

    [GeneratedRegex(@"\b(?:Task(?:<[^>]+>)?|void|\w+)\s+(?<name>\w+)(?:<[^>]+>)?\(", RegexOptions.CultureInvariant)]
    private static partial Regex MemberName();

    [GeneratedRegex(@"\b(?<name>\w+)\(", RegexOptions.CultureInvariant)]
    private static partial Regex Call();

    /// <summary>Handler-ele unei surse care nu cer tranzactia, ca „Clasa.HandleAsync(Eveniment)”.</summary>
    internal static IEnumerable<string> HandlersWithoutTransaction(string source)
    {
        foreach (Match match in ConsumerClass().Matches(source))
        {
            var name = match.Groups["name"].Value;
            if (Allowed.ContainsKey(name))
            {
                continue;
            }

            var members = MemberStart().Split(Body(source, match.Index)).ToList();
            var requiring = members.Where(m => m.Contains("RequireTransaction()", StringComparison.Ordinal))
                .Select(m => MemberName().Match(m)).Where(m => m.Success).Select(m => m.Groups["name"].Value).ToHashSet(StringComparer.Ordinal);
            foreach (var member in members.Where(m => HandlerDeclaration().IsMatch(m)))
            {
                var body = member[HandlerDeclaration().Match(member).Index..];
                var calls = Call().Matches(body).Select(c => c.Groups["name"].Value).Skip(1);
                if (!body.Contains("RequireTransaction()", StringComparison.Ordinal) && !calls.Any(requiring.Contains))
                {
                    var evt = Regex.Match(body, @"HandleAsync\((?:[\w.]+\.)?(\w+)\s").Groups[1].Value;
                    yield return $"{name}.HandleAsync({evt})";
                }
            }
        }
    }

    // Corpul clasei: de la prima acolada dupa declaratie pana la acolada pereche.
    private static string Body(string source, int start)
    {
        var open = source.IndexOf('{', start);
        var depth = 0;
        for (var i = open; i < source.Length; i++)
        {
            depth += source[i] switch { '{' => 1, '}' => -1, _ => 0 };
            if (depth == 0)
            {
                return source[open..(i + 1)];
            }
        }

        return source[open..];
    }

    [Fact]
    [Trait("Regula", "NET-22")]
    public void The_check_finds_a_handler_that_does_not_ask_for_the_transaction()
    {
        const string source = """
            public sealed class Good(IDbSession session, IStore store) : IIntegrationEventHandler<A>, IIntegrationEventHandler<B>
            {
                public Task HandleAsync(A evt, CancellationToken ct) => Post(evt, ct);

                public async Task HandleAsync(B evt, CancellationToken ct)
                {
                    session.RequireTransaction();
                    await store.SaveAsync(evt, ct);
                }

                private Task Post(IntegrationEvent evt, CancellationToken ct)
                {
                    session.RequireTransaction();
                    return store.SaveAsync(evt, ct);
                }
            }

            public sealed class Bad(IStore store) : IIntegrationEventHandler<C>
            {
                public Task HandleAsync(C evt, CancellationToken ct) => store.SaveAsync(evt, ct);
            }
            """;

        Assert.Equal(["Bad.HandleAsync(C)"], HandlersWithoutTransaction(source));
    }

    [Fact]
    [Trait("Regula", "NET-22")]
    public void Every_event_consumer_asks_for_the_dispatcher_transaction()
    {
        var root = TodaySourceTests.RepositoryRoot();
        var offenders = Directory.EnumerateFiles(Path.Combine(root, "src", "Modules"), "*.cs", SearchOption.AllDirectories)
            .Select(path => (Path: path, Relative: Path.GetRelativePath(root, path).Replace('\\', '/')))
            .Where(f => !f.Relative.Contains("/bin/", StringComparison.Ordinal) && !f.Relative.Contains("/obj/", StringComparison.Ordinal)
                && !f.Relative.Contains(".Tests/", StringComparison.Ordinal))
            .SelectMany(f => HandlersWithoutTransaction(File.ReadAllText(f.Path)).Select(h => $"{f.Relative}: {h}"))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(offenders.Count == 0, "NET-22: consumatorul cere tranzactia dispecerului (session.RequireTransaction()) inainte de prima scriere: "
            + string.Join(Environment.NewLine, offenders));
    }
}
