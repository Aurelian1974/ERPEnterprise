namespace Erp.Finance.Domain.Declarations;

/// <summary>Un rand al maparii formularului (fin.TaxFormRowMapping, C4.3b): randul calculat si coloana lui, randul formularului si campul (1 baza, 2 taxa).</summary>
public sealed record TaxFormRow(string OperationTypeCode, string ColumnCode, string RowCode, byte FormField);

/// <summary>Versiunea formularului in vigoare pentru perioada (fin.TaxFormVersion) si maparea randurilor ei.</summary>
public sealed record TaxFormMapping(int VersionId, string Version, string? XmlNamespace, IReadOnlyList<TaxFormRow> Rows);

/// <summary>Valorile unui rand al formularului: campul 1 (baza), campul 2 (taxa) si daca randul se scrie si cand e zero (totalurile).</summary>
public sealed record FormRowValue(string RowCode, decimal Base, decimal Vat, bool Always);

/// <summary>
/// Randurile formularului D300 (C4 3.2, 3.4) din maparea versionata a versiunii in vigoare (fin.TaxFormRowMapping, C4.3b), nu din cod: fiecare
/// rand calculat (tipul de operatiune, TOTAL, PRORATA, CARRIED) si coloana lui merg pe randul si campul formularului; taxarea inversa la
/// achizitii are un rand colectat si unul deductibil. Un rand calculat fara mapare nu ajunge in formular. Numerele de rand se confirma pe XSD-ul
/// ANAF al versiunii (RAMAS 4); XML-ul scrie campul 1 pe R{rand}_1 si campul 2 pe R{rand}_2.
/// </summary>
public static class D300Layout
{
    public static IReadOnlyList<FormRowValue> Aggregate(IEnumerable<TaxLine> lines, TaxFormMapping mapping)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(mapping);
        var targets = mapping.Rows.ToLookup(r => (r.OperationTypeCode, r.ColumnCode));
        var result = new Dictionary<string, (decimal Base, decimal Vat, bool Always)>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            foreach (var target in targets[(line.RowCode, line.ColumnCode)])
            {
                var current = result.GetValueOrDefault(target.RowCode);
                var always = current.Always || line.RowCode == "TOTAL";
                result[target.RowCode] = target.FormField == 1 ? (current.Base + line.Value, current.Vat, always) : (current.Base, current.Vat + line.Value, always);
            }
        }

        return result.OrderBy(r => RowKey(r.Key)).ThenBy(r => r.Key, StringComparer.Ordinal)
            .Select(r => new FormRowValue(r.Key, r.Value.Base, r.Value.Vat, r.Value.Always)).ToList();
    }

    /// <summary>Ordinea numerica a randurilor (5, 5.1, 10), nu cea alfabetica.</summary>
    private static decimal RowKey(string row) =>
        decimal.TryParse(row, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : decimal.MaxValue;
}

/// <summary>Un rand al comparatiei cu decontul precompletat P300 (RO e-TVA, C4 3.4).</summary>
public sealed record PrecompletedDifference(string RowCode, string ColumnCode, decimal Declared, decimal Precompleted, decimal Difference, bool IsOverThreshold);

/// <summary>
/// Comparatia D300 – P300 (RO e-TVA, decizia 5): pe fiecare rand, diferenta e peste prag cand e de cel putin 5.000 lei si de cel putin 20% din
/// valoarea precompletata (pragurile din 2026, livrate ca parametri). Nu blocheaza generarea; randurile peste prag cer explicatie.
/// </summary>
public static class PrecompletedVatComparison
{
    public const decimal MinimumAmount = 5000m;
    public const decimal MinimumPercent = 20m;

    public static IReadOnlyList<PrecompletedDifference> Compare(IReadOnlyDictionary<(string Row, string Column), decimal> declared,
        IReadOnlyDictionary<(string Row, string Column), decimal> precompleted, decimal minimumAmount = MinimumAmount, decimal minimumPercent = MinimumPercent)
    {
        ArgumentNullException.ThrowIfNull(declared);
        ArgumentNullException.ThrowIfNull(precompleted);
        return declared.Keys.Union(precompleted.Keys).OrderBy(k => k.Row, StringComparer.Ordinal).ThenBy(k => k.Column, StringComparer.Ordinal).Select(k =>
        {
            var d = declared.GetValueOrDefault(k);
            var p = precompleted.GetValueOrDefault(k);
            var diff = d - p;
            var over = Math.Abs(diff) >= minimumAmount && Math.Abs(diff) * 100m >= minimumPercent * Math.Abs(p);
            return new PrecompletedDifference(k.Row, k.Column, d, p, diff, over);
        }).ToList();
    }

    /// <summary>Valorile D300 pe randurile formularului versiunii, in cheile comparatiei (R{rand}, BASE/VAT).</summary>
    public static IReadOnlyDictionary<(string Row, string Column), decimal> Declared(IEnumerable<TaxLine> lines, TaxFormMapping mapping) =>
        D300Layout.Aggregate(lines, mapping).SelectMany(r => new[]
        {
            ((Row: $"R{r.RowCode}", Column: "BASE"), r.Base), ((Row: $"R{r.RowCode}", Column: "VAT"), r.Vat),
        }).Where(x => x.Item2 != 0).ToDictionary(x => x.Item1, x => x.Item2);
}
