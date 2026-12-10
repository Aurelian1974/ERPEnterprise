namespace Erp.FixedAssets.Domain;

/// <summary>
/// Datele unui regim pentru planul datat (02.15 M3 3.1): parametrii metodei (<see cref="DepreciationPlanInput"/>, pe valoarea amortizabila ramasa,
/// adica valoarea neta minus valoarea reziduala), prima luna calendaristica a planului, valoarea reziduala, conventia „jumatate de luna”
/// (numai IFRS, M1 3.6), lunile suspendate cunoscute (conservarea, M4 3.3: prelungesc durata) si ultima luna amortizata (iesirea, M5).
/// </summary>
public sealed record AssetBookPlanInput(DepreciationPlanInput Plan, DateOnly FirstMonth, decimal SalvageValue = 0m, bool HalfMonth = false,
    IReadOnlySet<DateOnly>? SuspendedMonths = null, DateOnly? LastMonth = null);

/// <summary>Un rand al planului datat: luna calendaristica, luna de functionare, valorile nete (cu valoarea reziduala), cota, faza, suspendarea.</summary>
public sealed record ScheduleRow(DateOnly PeriodMonth, int MonthNo, decimal OpeningNet, decimal Amount, decimal ClosingNet, DepreciationPhase Phase,
    bool IsSuspended, decimal? Units = null);

/// <summary>
/// Planul lunar datat al unui regim (02.15 M3 3.1, 4.3), pur, peste <see cref="DepreciationPlanCalculator"/>: aceleasi reguli pe metoda, plus
/// datarea pe luni calendaristice, lunile suspendate (cota 0, nu consuma durata, deci planul se prelungeste cu ele), conventia „jumatate de luna”
/// (prima luna are jumatate din cota, iar cealalta jumatate se adauga intr-o luna la sfarsitul duratei), oprirea la iesire si metoda pe unitati produse.
/// Rotunjirea vine din IPrecisionService (NET-14), prin <c>round</c>.
/// </summary>
public static class DepreciationSchedule
{
    public static IReadOnlyList<ScheduleRow> Build(AssetBookPlanInput input, Func<decimal, decimal> round)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(round);
        if (input.FirstMonth.Day != 1 || input.LastMonth is { Day: not 1 })
        {
            throw new ArgumentException("Lunile planului se dau prin prima zi a lunii.", nameof(input));
        }

        var months = DepreciationPlanCalculator.Calculate(input.Plan, round);
        if (input.HalfMonth && input.Plan.ElapsedMonths == 0 && months.Count > 0)
        {
            months = HalveFirstMonth(months, round);
        }

        var rows = new List<ScheduleRow>(months.Count);
        var suspended = input.SuspendedMonths ?? new HashSet<DateOnly>();
        var month = input.FirstMonth;
        var index = 0;
        while (index < months.Count && (input.LastMonth is not { } last || month <= last))
        {
            if (suspended.Contains(month))
            {
                var net = months[index].OpeningNet + input.SalvageValue;
                rows.Add(new ScheduleRow(month, months[index].MonthNo, net, 0m, net, months[index].Phase, true));
            }
            else
            {
                var m = months[index++];
                rows.Add(new ScheduleRow(month, m.MonthNo, m.OpeningNet + input.SalvageValue, m.Amount, m.ClosingNet + input.SalvageValue, m.Phase, false));
            }

            month = month.AddMonths(1);
        }

        return rows;
    }

    /// <summary>
    /// Cota pe unitati produse a unei luni (M3 3.1, 3.3): valoarea amortizabila ramasa × unitatile lunii / unitatile ramase din estimare, plafonata la
    /// valoarea ramasa; cand unitatile lunii ating restul estimarii, cota inchide exact valoarea. Fara citire sau fara unitati, cota e 0.
    /// </summary>
    public static decimal UnitsAmount(decimal remainingDepreciable, decimal monthUnits, decimal remainingUnits, Func<decimal, decimal> round)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (remainingDepreciable <= 0m || monthUnits <= 0m || remainingUnits <= 0m)
        {
            return 0m;
        }

        return monthUnits >= remainingUnits ? remainingDepreciable : Math.Min(remainingDepreciable, round(remainingDepreciable * monthUnits / remainingUnits));
    }

    /// <summary>
    /// Ultima luna amortizata la o iesire (M1 3.6 <c>StopConvention</c>): 1 = luna iesirii inclusiv (livrat), 2 = luna anterioara iesirii.
    /// </summary>
    public static DateOnly LastDepreciatedMonth(DateOnly exitDate, byte stopConvention)
    {
        var month = new DateOnly(exitDate.Year, exitDate.Month, 1);
        return stopConvention switch
        {
            1 => month,
            2 => month.AddMonths(-1),
            _ => throw new ArgumentOutOfRangeException(nameof(stopConvention), stopConvention, null),
        };
    }

    /// <summary>
    /// Prima luna de amortizare dupa PIF (M1 3.6 <c>StartConvention</c>): 1 = luna urmatoare (regula romaneasca), 2 si 3 = luna PIF-ului
    /// (la 3 cu jumatate de cota). Aceeasi regula ca in <c>fa.usp_AssetCommissioning_Validate</c>.
    /// </summary>
    public static DateOnly FirstDepreciatedMonth(DateOnly commissioningDate, byte startConvention)
    {
        var month = new DateOnly(commissioningDate.Year, commissioningDate.Month, 1);
        return startConvention switch
        {
            1 => month.AddMonths(1),
            2 or 3 => month,
            _ => throw new ArgumentOutOfRangeException(nameof(startConvention), startConvention, null),
        };
    }

    private static List<DepreciationPlanMonth> HalveFirstMonth(IReadOnlyList<DepreciationPlanMonth> months, Func<decimal, decimal> round)
    {
        var amounts = months.Select(m => m.Amount).ToList();
        var half = round(amounts[0] / 2m);
        amounts.Add(amounts[0] - half);
        amounts[0] = half;
        var result = new List<DepreciationPlanMonth>(amounts.Count);
        var net = months[0].OpeningNet;
        for (var i = 0; i < amounts.Count; i++)
        {
            var phase = months[Math.Min(i, months.Count - 1)].Phase;
            result.Add(new DepreciationPlanMonth(months[0].MonthNo + i, net, amounts[i], net - amounts[i], phase));
            net -= amounts[i];
        }

        return result;
    }
}
