using System.Text.RegularExpressions;

namespace Erp.Architecture.Tests;

/// <summary>
/// NET-08: un parametru Dapper cu tip explicit (<c>DbString</c>, tabelele <c>Tvp</c>) nu se trimite niciodata null. Dapper il refuza la executie
/// („is an ICustomQueryParameter and cannot be null”), deci cererea fara valoarea optionala raspunde 500 (R310: patru ecrane). Valoarea care lipseste
/// se trimite ca <c>new DbString { Value = null, ... }</c>, iar lista care lipseste, ca tabel gol. Se citesc sursele din <c>src</c>.
/// </summary>
public sealed partial class OptionalParameterTests
{
    // Clasele si metodele care intorc un parametru: in fisierul lor se cheama direct, din afara cu numele clasei.
    [GeneratedRegex(@"\bclass\s+(?<type>\w+)|\b(?:DbString|ICustomQueryParameter)\s+(?<method>\w+)\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex Declarations();

    // Un parametru declarat ca putand lipsi sau un tabel cerut cu „?.”.
    [GeneratedRegex(@"\b(?:DbString|ICustomQueryParameter)\?|\?\.AsTableValuedParameter\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex NullableParameter();

    // Argumentele unui apel, cu cel mult doua niveluri de paranteze.
    private const string Arguments = @"\((?:[^()]|\((?:[^()]|\([^()]*\))*\))*\)";

    internal static IEnumerable<(string? Type, string Method)> ParameterMethods(string source)
    {
        string? type = null;
        foreach (Match match in Declarations().Matches(source))
        {
            if (match.Groups["type"].Success)
            {
                type = match.Groups["type"].Value;
            }
            else
            {
                yield return (type, match.Groups["method"].Value);
            }
        }
    }

    /// <summary>
    /// Conditia care da null pe o ramura si un parametru pe cealalta, ori tipul nullable. <paramref name="shared"/>: metodele din alte fisiere, ca
    /// <c>Clasa.Metoda</c>. Nu prinde null-ul venit dintr-un <c>switch</c> sau dintr-o variabila de tip <c>object</c> (raman la revizuire).
    /// </summary>
    internal static bool SendsNullParameter(string source, IEnumerable<string> shared)
    {
        if (NullableParameter().IsMatch(source))
        {
            return true;
        }

        var methods = string.Join('|', ParameterMethods(source).Select(m => m.Method).Concat(shared).Distinct(StringComparer.Ordinal).Select(Regex.Escape));
        var call = methods.Length == 0 ? string.Empty : $@"|(?<![\w.])(?:{methods})\s*{Arguments}";
        var parameter = $@"(?:new\s+(?:Dapper\.)?DbString\s*(?:\(\s*\)\s*)?\{{[^{{}}]*\}}{call}|[\w.]+(?:\s*{Arguments})?\s*\.AsTableValuedParameter\s*{Arguments})";
        return Regex.IsMatch(source, $@"\?\s*null\s*:\s*{parameter}|\?\s*{parameter}\s*:\s*null\b", RegexOptions.CultureInvariant);
    }

    [Theory]
    [Trait("Regula", "NET-08")]
    [InlineData("new { ChangeKind = kind is null ? null : new DbString { Value = kind, IsAnsi = true, Length = 20 }, Status = status }", true)]
    [InlineData("new { ChangeKind = kind is { } k ? new DbString { Value = k, Length = 20 } : null }", true)]
    [InlineData("private static DbString Ansi(string value) => new() { Value = value };\nnew { EntityType = type is null ? null : Ansi(type), Top = 20 }", true)]
    [InlineData("private static DbString Ansi(string value) => new() { Value = value };\nnew { EntityType = type is null\n    ? null\n    : Ansi(type.Trim()) }", true)]
    [InlineData("new { Group = args.Group is null ? null : Shared.Ansi(args.Group, 20) }", true)]
    [InlineData("new { Group = args.Group is not null ? Shared.Ansi(args.Group.Trim(), 20) : null }", true)]
    [InlineData("new { Ids = ids is null ? null : Tvp.Ids(ids, \"core.IdList\") }", true)]
    [InlineData("new { Ids = ids is null ? null : table.AsTableValuedParameter(\"core.IdList\") }", true)]
    [InlineData("new { Ids = table?.AsTableValuedParameter(\"core.IdList\") }", true)]
    [InlineData("private static DbString? Ansi(string? value) => null;", true)]
    [InlineData("new { ChangeKind = new DbString { Value = kind, IsAnsi = true, Length = 20 }, Status = status }", false)]
    [InlineData("new { Code = new DbString { Value = string.IsNullOrWhiteSpace(code) ? null : code, IsAnsi = true, Length = 40 } }", false)]
    [InlineData("private static DbString Ansi(string? value) => new() { Value = value };\nnew { EntityType = Ansi(type), CompanyId = id == 0 ? null : (int?)id }", false)]
    [InlineData("var reason = json is null ? null : Text(json.Value, \"error\");", false)]
    [InlineData("new { Group = Shared.Ansi(group, 20), Rate = rate is null ? null : Other.Ansi(rate) }", false)]
    public void A_parameter_sent_as_null_is_found(string source, bool expected) =>
        Assert.Equal(expected, SendsNullParameter(source, ["Shared.Ansi", "Tvp.Ids"]));

    [Fact]
    [Trait("Regula", "NET-08")]
    public void Optional_values_are_sent_inside_the_parameter_not_as_a_null_parameter()
    {
        var root = TodaySourceTests.RepositoryRoot();
        var sources = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Select(path => (Path: path, Relative: Path.GetRelativePath(root, path).Replace('\\', '/')))
            .Where(f => !f.Relative.Contains("/bin/", StringComparison.Ordinal) && !f.Relative.Contains("/obj/", StringComparison.Ordinal)
                && !f.Relative.Contains(".Tests/", StringComparison.Ordinal) && !f.Relative.StartsWith("src/Tests/", StringComparison.Ordinal))
            .Select(f => (f.Relative, Source: File.ReadAllText(f.Path)))
            .Where(f => f.Source.Contains("DbString", StringComparison.Ordinal) || f.Source.Contains("ICustomQueryParameter", StringComparison.Ordinal)
                || f.Source.Contains("AsTableValuedParameter", StringComparison.Ordinal) || f.Source.Contains("using Erp.Data;", StringComparison.Ordinal))
            .ToList();
        var shared = sources.SelectMany(f => ParameterMethods(f.Source)).Select(m => $"{m.Type}.{m.Method}").Distinct(StringComparer.Ordinal).ToList();
        Assert.Contains("Tvp.Ids", shared);

        var offenders = sources.Where(f => SendsNullParameter(f.Source, shared)).Select(f => f.Relative).Order(StringComparer.Ordinal).ToList();
        Assert.True(offenders.Count == 0, "NET-08: valoarea care lipseste se trimite in parametru (new DbString { Value = null, ... }, tabel gol), "
            + "nu ca parametru null, pe care Dapper il refuza: " + string.Join(", ", offenders));
    }
}
