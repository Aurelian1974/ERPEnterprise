namespace Erp.Finance.Domain.Declarations;

/// <summary>
/// Un tip de operatiune din registrul perioadei (C4 3.4): sensul, baza, TVA-ul, partea deductibila si partea nedeductibila dupa pro-rata a
/// randurilor marcate (art. 300 Cod fiscal, C4.3b).
/// </summary>
public sealed record VatSummaryRow(byte Direction, string OperationTypeCode, string Name, decimal BaseRon, decimal VatRon, decimal DeductibleRon, decimal ProrataRon = 0);

/// <summary>
/// Un rand al declaratiei: codul randului, coloana, eticheta, ordinea si valoarea calculata. IsManual: rand pur declarativ (C4 regula 5),
/// completat manual cu motiv; valoarea calculata e doar propunerea.
/// </summary>
public sealed record TaxLine(string RowCode, string ColumnCode, string Label, int SortOrder, decimal Value, bool IsManual = false);

public sealed record TaxComputation(IReadOnlyList<TaxLine> Lines, decimal AmountDue, decimal AmountRefundable);

/// <summary>
/// Decontul de TVA (D300, C4 3.4), ca functie pura din registrul perioadei: baza si TVA-ul pe tip de operatiune (inclusiv regularizarile L-REG si
/// A-REG, C4.3b), TVA colectata (livrarile si taxarea inversa la achizitii), TVA deductibila (achizitiile cu drept de deducere, dupa procentul de
/// deducere al randului), partea nedeductibila dupa pro-rata (randul PRORATA, cu procentul firmei), soldul de rambursat reportat din decontul
/// anterior (CARRIED, cand nu s-a cerut rambursarea), de plata sau de rambursat. Randurile sunt pe codurile interne; maparea pe randurile
/// formularului ANAF e in tabelul versionat (D300Layout, C4.3b). Randurile pur declarative (C4.2b, decizia 4) se completeaza manual, cu motiv:
/// soldul reportat (CARRIED, propus din decontul anterior) si regularizarile cerute de lege la colectata si deductibila (ADJUST); valoarea
/// manuala inlocuieste propunerea in totaluri.
/// </summary>
public static class D300
{
    private static readonly string[] ReverseChargePurchases = ["A-IC-B", "A-IC-S", "A-AE"];

    public const string Carried = "CARRIED";
    public const string Adjust = "ADJUST";

    public static TaxComputation Compute(IReadOnlyList<VatSummaryRow> rows, decimal carriedRefund = 0, decimal? prorataPercent = null,
        IReadOnlyDictionary<(string Row, string Column), decimal>? manual = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        decimal Manual(string row, string column, decimal proposed) => manual is not null && manual.TryGetValue((row, column), out var v) ? v : proposed;
        var lines = new List<TaxLine>();
        var order = 0;
        foreach (var r in rows.OrderBy(r => r.Direction).ThenBy(r => r.OperationTypeCode, StringComparer.Ordinal))
        {
            lines.Add(new TaxLine(r.OperationTypeCode, "BASE", r.Name, ++order, r.BaseRon));
            lines.Add(new TaxLine(r.OperationTypeCode, "VAT", r.Name, order, r.VatRon));
        }

        var collected = rows.Where(r => r.Direction == VatRegister.Sales).Sum(r => r.VatRon)
            + rows.Where(r => r.Direction == VatRegister.Purchases && ReverseChargePurchases.Contains(r.OperationTypeCode)).Sum(r => r.VatRon);
        var deductible = rows.Where(r => r.Direction == VatRegister.Purchases).Sum(r => r.DeductibleRon);
        var prorata = rows.Sum(r => r.ProrataRon);
        if (prorataPercent is not null || prorata != 0)
        {
            lines.Add(new TaxLine("PRORATA", "PERCENT", "Pro-rata (%)", 900, prorataPercent ?? 100m));
            lines.Add(new TaxLine("PRORATA", "VAT", "TVA nedeductibilă după pro-rata", 901, prorata));
        }

        var proposedCarried = Math.Max(0, carriedRefund);
        lines.Add(new TaxLine(Adjust, "COLLECTED", "Regularizări ale TVA colectate cerute de lege", 950, 0, IsManual: true));
        lines.Add(new TaxLine(Adjust, "DEDUCTIBLE", "Regularizări ale TVA deductibile cerute de lege", 951, 0, IsManual: true));
        lines.Add(new TaxLine(Carried, "VAT", "Soldul de rambursat reportat din decontul anterior", 999, proposedCarried, IsManual: true));
        collected += Manual(Adjust, "COLLECTED", 0);
        deductible += Manual(Adjust, "DEDUCTIBLE", 0);
        var carried = Math.Max(0, Manual(Carried, "VAT", proposedCarried));

        var due = Math.Max(0, collected - deductible - carried);
        var refundable = Math.Max(0, deductible + carried - collected);
        lines.Add(new TaxLine("TOTAL", "COLLECTED", "TVA colectată", 1000, collected));
        lines.Add(new TaxLine("TOTAL", "DEDUCTIBLE", "TVA deductibilă", 1001, deductible));
        lines.Add(new TaxLine("TOTAL", "DUE", "TVA de plată", 1002, due));
        lines.Add(new TaxLine("TOTAL", "REFUND", "TVA de rambursat", 1003, refundable));
        return new TaxComputation(lines, due, refundable);
    }
}
