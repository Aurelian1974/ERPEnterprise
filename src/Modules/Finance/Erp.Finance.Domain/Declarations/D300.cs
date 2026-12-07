namespace Erp.Finance.Domain.Declarations;

/// <summary>
/// Un tip de operatiune din registrul perioadei (C4 3.4): sensul, baza, TVA-ul, partea deductibila si partea nedeductibila dupa pro-rata a
/// randurilor marcate (art. 300 Cod fiscal, C4.3b).
/// </summary>
public sealed record VatSummaryRow(byte Direction, string OperationTypeCode, string Name, decimal BaseRon, decimal VatRon, decimal DeductibleRon, decimal ProrataRon = 0);

/// <summary>Un rand al declaratiei: codul randului, coloana, eticheta, ordinea si valoarea calculata.</summary>
public sealed record TaxLine(string RowCode, string ColumnCode, string Label, int SortOrder, decimal Value);

public sealed record TaxComputation(IReadOnlyList<TaxLine> Lines, decimal AmountDue, decimal AmountRefundable);

/// <summary>
/// Decontul de TVA (D300, C4 3.4), ca functie pura din registrul perioadei: baza si TVA-ul pe tip de operatiune (inclusiv regularizarile L-REG si
/// A-REG, C4.3b), TVA colectata (livrarile si taxarea inversa la achizitii), TVA deductibila (achizitiile cu drept de deducere, dupa procentul de
/// deducere al randului), partea nedeductibila dupa pro-rata (randul PRORATA, cu procentul firmei), soldul de rambursat reportat din decontul
/// anterior (CARRIED, cand nu s-a cerut rambursarea), de plata sau de rambursat. Randurile sunt pe codurile interne; maparea pe randurile
/// formularului ANAF e in tabelul versionat (D300Layout, C4.3b).
/// </summary>
public static class D300
{
    private static readonly string[] ReverseChargePurchases = ["A-IC-B", "A-IC-S", "A-AE"];

    public static TaxComputation Compute(IReadOnlyList<VatSummaryRow> rows, decimal carriedRefund = 0, decimal? prorataPercent = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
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

        var carried = Math.Max(0, carriedRefund);
        if (carried != 0)
        {
            lines.Add(new TaxLine("CARRIED", "VAT", "Soldul de rambursat reportat din decontul anterior", 999, carried));
        }

        var due = Math.Max(0, collected - deductible - carried);
        var refundable = Math.Max(0, deductible + carried - collected);
        lines.Add(new TaxLine("TOTAL", "COLLECTED", "TVA colectată", 1000, collected));
        lines.Add(new TaxLine("TOTAL", "DEDUCTIBLE", "TVA deductibilă", 1001, deductible));
        lines.Add(new TaxLine("TOTAL", "DUE", "TVA de plată", 1002, due));
        lines.Add(new TaxLine("TOTAL", "REFUND", "TVA de rambursat", 1003, refundable));
        return new TaxComputation(lines, due, refundable);
    }
}
