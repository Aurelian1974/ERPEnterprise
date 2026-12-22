using System.Globalization;
using Erp.Core.Contracts;

namespace Erp.Finance.Domain.Reporting;

/// <summary>Rezultatul unei corelatii oficiale (C5 3.6, C5.2b): cele doua parti si daca relatia e respectata.</summary>
public sealed record CorrelationResult(decimal Left, decimal Right, bool Passed);

/// <summary>
/// Calculele situatiilor financiare peste valorile randurilor (C5.2b): rotunjirea la lei (randurile pe conturi rotunjite, totalurile recalculate
/// din ele, ca formularul sa fie coerent pe numere intregi, ca in fisierul ANAF N(15)), corelatiile intre formulare si codul elementului XML.
/// </summary>
public static class StatementMath
{
    /// <summary>
    /// Valorile in lei fara zecimale: randurile fara referinte la alte randuri se rotunjesc (jumatatea in sus, departe de zero), iar randurile care
    /// refera alte randuri (totaluri, profit / pierdere) se recalculeaza din cele rotunjite.
    /// </summary>
    public static IReadOnlyDictionary<string, decimal> ToLei(IReadOnlyDictionary<string, FormulaNode> formulas, IReadOnlyDictionary<string, decimal> values,
        PrecisionInfo amounts)
    {
        ArgumentNullException.ThrowIfNull(formulas);
        ArgumentNullException.ThrowIfNull(values);
        var rounded = formulas.ToDictionary(f => f.Key,
            f => ReportFormula.References(f.Value).Rows.Count == 0 ? new NumberNode(Lei(values.GetValueOrDefault(f.Key))) : f.Value, StringComparer.Ordinal);
        return ReportFormula.Evaluate(rounded, _ => 0m, amounts);
    }

    // NET-14, exceptie: situatiile financiare se depun in lei intregi (formularele ANAF, N(15))
    public static decimal Lei(decimal value) => Math.Round(value, 0, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Evalueaza o corelatie „parte operator parte” (=, &gt;=, &lt;=) peste randurile date; null daca expresia refera un rand care lipseste (formularul nu
    /// face parte din setul categoriei).
    /// </summary>
    public static CorrelationResult? Check(string expression, IReadOnlyDictionary<string, decimal> values, PrecisionInfo amounts)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expression);
        ArgumentNullException.ThrowIfNull(values);
        var (op, at) = expression.IndexOf(">=", StringComparison.Ordinal) is var ge and >= 0 ? (">=", ge)
            : expression.IndexOf("<=", StringComparison.Ordinal) is var le and >= 0 ? ("<=", le)
            : ("=", expression.IndexOf('=', StringComparison.Ordinal));
        if (at < 0)
        {
            throw new ReportFormulaException($"Corelația „{expression}” nu are operator de comparație.");
        }

        var left = ReportFormula.Parse(expression[..at]);
        var right = ReportFormula.Parse(expression[(at + op.Length)..]);
        var referenced = ReportFormula.References(left).Rows.Concat(ReportFormula.References(right).Rows);
        if (referenced.Any(r => !values.ContainsKey(r)))
        {
            return null;
        }

        var rows = values.ToDictionary(v => v.Key, v => (FormulaNode)new NumberNode(v.Value), StringComparer.Ordinal);
        rows["\u0001L"] = left;
        rows["\u0001R"] = right;
        var result = ReportFormula.Evaluate(rows, _ => 0m, amounts);
        var (l, r) = (result["\u0001L"], result["\u0001R"]);
        return new CorrelationResult(l, r, op switch { ">=" => l >= r, "<=" => l <= r, _ => l == r });
    }

    /// <summary>
    /// Elementul XML al unei celule (structura ANAF): „F10.35” cu coloana 2 → „F10_0352”, „F10.301” → „F10_3011”; null pentru randurile de
    /// control (C1, C2) si pentru codurile cu coloana proprie (F40).
    /// </summary>
    public static string? ElementCode(string rowCode, int column)
    {
        ArgumentNullException.ThrowIfNull(rowCode);
        var parts = rowCode.Split('.');
        return parts.Length == 2 && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var row) && row is > 0 and < 1000
            ? string.Create(CultureInfo.InvariantCulture, $"{parts[0]}_{row:000}{column}")
            : null;
    }
}
