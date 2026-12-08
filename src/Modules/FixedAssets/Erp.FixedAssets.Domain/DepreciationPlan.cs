using System.Globalization;

namespace Erp.FixedAssets.Domain;

/// <summary>Faza metodei pe un rand al planului (02.15 M3 3.1, MethodPhase).</summary>
public enum DepreciationPhase : byte
{
    Linear = 1,
    Degressive = 2,
    FirstYear = 3,
    None = 4,
}

/// <summary>Un rand lunar al planului: luna de functionare (1 = prima luna amortizata), valoarea neta la inceput, cota si valoarea neta la sfarsit.</summary>
public sealed record DepreciationPlanMonth(int MonthNo, decimal OpeningNet, decimal Amount, decimal ClosingNet, DepreciationPhase Phase)
{
    /// <summary>Anul de functionare (12 luni de la inceputul amortizarii, nu an calendaristic, M1 3.6).</summary>
    public int OperatingYear => ((MonthNo - 1) / 12) + 1;
}

/// <summary>
/// Datele unui regim pentru plan: metoda si parametrii profilului, valoarea amortizabila ramasa si lunile ramase. Calculul porneste de la
/// valoarea si durata ramase, deci serveste si recalcularilor prospective (M3 4.2, M4): <paramref name="ElapsedMonths"/> spune cate luni de
/// functionare au trecut, ca anul de functionare al degresivului si al acceleratului sa ramana cel initial.
/// </summary>
public sealed record DepreciationPlanInput(DepreciationMethod Method, decimal DepreciableValue, int RemainingMonths, int TotalLifeMonths,
    string? DegressiveCoefficients = null, decimal? AcceleratedFirstYearPct = null, bool SwitchToLinear = true, byte RoundingMode = 1,
    int ElapsedMonths = 0);

/// <summary>
/// Calculatorul planului de amortizare (02.15 M1 3.6 si M3 3.1), pur: acelasi cod pentru previzualizarea din m1-04, planul fisei, proiectie si calculul
/// lunar. Rotunjirea vine din IPrecisionService (P7, NET-14), prin <c>round</c>.
/// Reguli (M1-A4): liniar = cota lunara rotunjita, diferenta in ultima luna (sau, la RoundingMode 2, cota anuala rotunjita impartita pe 12, diferenta
/// in luna a 12-a a anului); degresiv = valoarea ramasa la inceputul anului × cota degresiva, cu trecerea pe liniar (valoarea ramasa / anii ramasi)
/// cand aceasta e cel putin egala; accelerat = procentul din primul an, apoi liniar pe anii ramasi. La degresiv si accelerat suma anului se imparte pe
/// 12 luni, cu diferenta in ultima luna a anului; ultima luna a vietii inchide valoarea exact.
/// </summary>
public static class DepreciationPlanCalculator
{
    public static IReadOnlyList<DepreciationPlanMonth> Calculate(DepreciationPlanInput input, Func<decimal, decimal> round)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(round);
        if (input.RemainingMonths <= 0 || input.DepreciableValue <= 0m)
        {
            return [];
        }

        return input.Method switch
        {
            DepreciationMethod.Linear => input.RoundingMode == 2 ? ByYear(input, round, LinearYear) : Linear(input, round),
            DepreciationMethod.Degressive => ByYear(input, round, DegressiveYear),
            DepreciationMethod.Accelerated => ByYear(input, round, AcceleratedYear),
            DepreciationMethod.None => [],
            // Pe unitati produse cota depinde de citirile lunii (M3 3.3); planul nu are cote fixe.
            DepreciationMethod.UnitsOfProduction => [],
            _ => throw new ArgumentOutOfRangeException(nameof(input), input.Method, null),
        };
    }

    /// <summary>Totalurile pe ani de functionare, ca in tabelul din M1 3.6.</summary>
    public static IReadOnlyList<decimal> YearTotals(IReadOnlyList<DepreciationPlanMonth> plan) =>
        [.. plan.GroupBy(m => m.OperatingYear).OrderBy(g => g.Key).Select(g => g.Sum(m => m.Amount))];

    /// <summary>Coeficientul degresiv pentru durata in ani, din lista „2-5:1.5;5-10:2.0;10-:2.5” (intervale inchise la stanga); null in afara listei.</summary>
    public static decimal? DegressiveCoefficient(string coefficients, decimal lifeYears)
    {
        ArgumentNullException.ThrowIfNull(coefficients);
        foreach (var part in coefficients.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var (range, value) = (part.Split(':')[0], part.Split(':')[1]);
            var bounds = range.Split('-');
            var from = decimal.Parse(bounds[0], CultureInfo.InvariantCulture);
            var to = bounds.Length > 1 && bounds[1].Length > 0 ? decimal.Parse(bounds[1], CultureInfo.InvariantCulture) : (decimal?)null;
            if (lifeYears >= from && (to is null || lifeYears < to))
            {
                return decimal.Parse(value, CultureInfo.InvariantCulture);
            }
        }

        return null;
    }

    /// <summary>True daca lista de coeficienti are forma „de-la-pana:coeficient;...” cu valori pozitive.</summary>
    public static bool IsValidCoefficientList(string? coefficients)
    {
        if (string.IsNullOrWhiteSpace(coefficients))
        {
            return false;
        }

        foreach (var part in coefficients.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var pieces = part.Split(':');
            var bounds = pieces[0].Split('-');
            if (pieces.Length != 2 || bounds.Length != 2
                || !decimal.TryParse(bounds[0], NumberStyles.Number, CultureInfo.InvariantCulture, out var from)
                || (bounds[1].Length > 0 && (!decimal.TryParse(bounds[1], NumberStyles.Number, CultureInfo.InvariantCulture, out var to) || to <= from))
                || !decimal.TryParse(pieces[1], NumberStyles.Number, CultureInfo.InvariantCulture, out var coefficient) || coefficient <= 0m || from < 0m)
            {
                return false;
            }
        }

        return true;
    }

    private static List<DepreciationPlanMonth> Linear(DepreciationPlanInput input, Func<decimal, decimal> round)
    {
        var monthly = round(input.DepreciableValue / input.RemainingMonths);
        var months = new List<DepreciationPlanMonth>(input.RemainingMonths);
        var net = input.DepreciableValue;
        for (var i = 1; i <= input.RemainingMonths; i++)
        {
            var amount = i == input.RemainingMonths ? net : Math.Min(monthly, net);
            months.Add(new DepreciationPlanMonth(input.ElapsedMonths + i, net, amount, net - amount, DepreciationPhase.Linear));
            net -= amount;
        }

        return months;
    }

    /// <summary>
    /// Suma anului de functionare si faza ei, din valoarea ramasa la inceputul anului. O faza liniara intoarsa fixeaza cota anuala pentru restul
    /// vietii (trecerea degresivului pe liniar, anii de dupa primul la accelerat): diferenta de rotunjire se strange in ultimul an.
    /// </summary>
    private delegate (decimal Amount, DepreciationPhase Phase) YearRule(DepreciationPlanInput input, int operatingYear, decimal openingNet,
        decimal remainingYears, Func<decimal, decimal> round);

    private static List<DepreciationPlanMonth> ByYear(DepreciationPlanInput input, Func<decimal, decimal> round, YearRule rule)
    {
        var months = new List<DepreciationPlanMonth>(input.RemainingMonths);
        var net = input.DepreciableValue;
        var monthNo = input.ElapsedMonths;
        var lastMonth = input.ElapsedMonths + input.RemainingMonths;
        decimal? fixedLinear = null;
        while (monthNo < lastMonth)
        {
            var year = (monthNo / 12) + 1;
            var yearEnd = Math.Min(year * 12, lastMonth);
            var monthsInYear = yearEnd - monthNo;
            var remainingYears = (lastMonth - monthNo) / 12m;
            var (annual, phase) = fixedLinear is { } linear ? (linear, DepreciationPhase.Linear) : rule(input, year, net, remainingYears, round);
            if (phase == DepreciationPhase.Linear)
            {
                fixedLinear ??= annual;
            }

            // Suma anului (proportionala daca anul e incomplet), plafonata la valoarea ramasa; ultimul an inchide valoarea exact.
            var yearAmount = yearEnd == lastMonth ? net : Math.Min(net, monthsInYear == 12 ? annual : round(annual * monthsInYear / 12m));
            var monthly = round(yearAmount / monthsInYear);
            var left = yearAmount;
            for (var m = monthNo + 1; m <= yearEnd; m++)
            {
                var amount = m == yearEnd ? left : Math.Min(monthly, left);
                months.Add(new DepreciationPlanMonth(m, net, amount, net - amount, phase));
                net -= amount;
                left -= amount;
            }

            monthNo = yearEnd;
        }

        return months;
    }

    private static (decimal, DepreciationPhase) LinearYear(DepreciationPlanInput input, int year, decimal net, decimal remainingYears,
        Func<decimal, decimal> round) => (round(net / remainingYears), DepreciationPhase.Linear);

    private static (decimal, DepreciationPhase) DegressiveYear(DepreciationPlanInput input, int year, decimal net, decimal remainingYears,
        Func<decimal, decimal> round)
    {
        var lifeYears = input.TotalLifeMonths / 12m;
        var coefficient = DegressiveCoefficient(input.DegressiveCoefficients ?? string.Empty, lifeYears)
            ?? throw new InvalidOperationException($"Durata de {lifeYears} ani nu are coeficient degresiv.");
        var linear = round(net / remainingYears);
        var degressive = round(net * coefficient / lifeYears);
        return input.SwitchToLinear && linear >= degressive ? (linear, DepreciationPhase.Linear) : (degressive, DepreciationPhase.Degressive);
    }

    private static (decimal, DepreciationPhase) AcceleratedYear(DepreciationPlanInput input, int year, decimal net, decimal remainingYears,
        Func<decimal, decimal> round)
    {
        if (year == 1)
        {
            var pct = input.AcceleratedFirstYearPct ?? throw new InvalidOperationException("Metoda accelerată cere procentul din primul an.");
            // Procentul se aplica valorii de intrare; o recalculare in primul an porneste de la valoarea ramasa, raportata la lunile ramase ale anului.
            var full = round(input.DepreciableValue * pct / 100m);
            return (input.ElapsedMonths == 0 ? full : round(full * 12m / (12 - input.ElapsedMonths)), DepreciationPhase.FirstYear);
        }

        return (round(net / remainingYears), DepreciationPhase.Linear);
    }
}
