using System.Text.RegularExpressions;

namespace Erp.Architecture.Tests;

/// <summary>
/// NET-14: banii, preturile, cantitatile si cursurile se rotunjesc numai prin <c>PrecisionRounding</c> (folosit si de <c>IPrecisionService</c>), cu
/// zecimalele si modul politicii firmei. Se citesc sursele: <c>Math.Round</c> si <c>decimal.Round</c> apar numai in ajutoarele comune din
/// <c>Erp.Core.Contracts/Precision.cs</c> (rotunjirea, verificarea zecimalelor, indicatorii) sau pe o linie marcata <c>NET-14, exceptie: motiv</c>
/// (pe linie sau pe comentariul de deasupra). Hotarat de Aurelian la R108 (18.12.2026, varianta 1).
/// </summary>
public sealed partial class RoundingTests
{
    // Ajutoarele comune: singurul loc cu rotunjiri directe.
    private const string Helpers = "src/Modules/Core/Erp.Core.Contracts/Precision.cs";

    // Ce trece pe ajutoarele comune in pasii urmatori din R108 (G64: Finante, Achizitii; G65: Stocuri, Mijloace fixe, planurile de facturare impreuna
    // cu sales.usp_BillingPlan_Index din R112); lista se goleste.
    private static readonly string[] Pending =
    [
        "src/Modules/Finance/",
        "src/Modules/Purchasing/",
        "src/Modules/Inventory/",
        "src/Modules/FixedAssets/",
        "src/Modules/Sales/Erp.Sales.Application/BillingPlans/BillingPlans.cs",
    ];

    private const string Marker = "NET-14, exceptie:";

    [GeneratedRegex(@"\b(?:Math|decimal|Decimal)\.Round\(", RegexOptions.CultureInvariant)]
    private static partial Regex RoundCall();

    /// <summary>Liniile unei surse (numerotate de la 1) cu o rotunjire directa nemarcata.</summary>
    internal static IEnumerable<int> UnmarkedRoundings(string source)
    {
        var lines = source.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.StartsWith("//", StringComparison.Ordinal) || !RoundCall().IsMatch(line) || line.Contains(Marker, StringComparison.Ordinal))
            {
                continue;
            }

            var above = i > 0 ? lines[i - 1].Trim() : string.Empty;
            if (!(above.StartsWith("//", StringComparison.Ordinal) && above.Contains(Marker, StringComparison.Ordinal)))
            {
                yield return i + 1;
            }
        }
    }

    [Fact]
    [Trait("Regula", "NET-14")]
    public void The_check_finds_an_unmarked_rounding()
    {
        const string source = """
            var a = PrecisionRounding.Amount(net * rate, precision);
            var b = Math.Round(net * rate, 2, MidpointRounding.AwayFromZero);
            // NET-14, exceptie: schema cere doua zecimale
            var c = Math.Round(value, 2);
            var d = decimal.Round(value, 0); // NET-14, exceptie: lei intregi in declaratie
            // Math.Round(x) intr-un comentariu nu conteaza
            var e = decimal.Round(value, 6);
            """;

        Assert.Equal([2, 7], UnmarkedRoundings(source));
    }

    [Fact]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.01-A10")]
    public void Money_is_rounded_only_through_the_common_precision_helpers()
    {
        var root = TodaySourceTests.RepositoryRoot();
        var offenders = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Select(path => (Path: path, Relative: Path.GetRelativePath(root, path).Replace('\\', '/')))
            .Where(f => !f.Relative.Contains("/bin/", StringComparison.Ordinal) && !f.Relative.Contains("/obj/", StringComparison.Ordinal)
                && !f.Relative.Contains(".Tests/", StringComparison.Ordinal) && !f.Relative.StartsWith("src/Tests/", StringComparison.Ordinal)
                && !string.Equals(f.Relative, Helpers, StringComparison.Ordinal)
                && !Pending.Any(p => f.Relative.StartsWith(p, StringComparison.Ordinal)))
            .SelectMany(f => UnmarkedRoundings(File.ReadAllText(f.Path)).Select(line => $"{f.Relative}:{line}"))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(offenders.Count == 0, "NET-14: rotunjirea trece prin PrecisionRounding, DecimalScale sau Indicator (Erp.Core.Contracts), "
            + $"ori linia poarta „{Marker} motiv”: " + string.Join(Environment.NewLine, offenders));
    }
}
