namespace Erp.FixedAssets.Domain;

/// <summary>Starea investitiei in curs (02.15 M2 3.5).</summary>
public enum ConstructionStatus : byte
{
    Active = 1,
    PartiallySettled = 2,
    Settled = 3,
    Cancelled = 9,
}

/// <summary>Felul costului investitiei (M2 3.5): factura (INC-FF), bon de consum (INC-BC), manopera si regia proprie, dobanda capitalizabila.</summary>
public enum ConstructionCostKind : byte
{
    SupplierInvoice = 1,
    StockIssue = 2,
    OwnLabor = 3,
    CapitalizedInterest = 4,
}

/// <summary>Repartizarea decontarii pe fise (M2 3.5): procentual, valoric sau pe o cheie (de exemplu suprafata).</summary>
public enum SettlementMethod : byte
{
    Percent = 1,
    Value = 2,
    Key = 3,
}

/// <summary>Regulile investitiei in curs (02.15 M2 3.5), pure.</summary>
public static class ConstructionRules
{
    /// <summary>
    /// Valorile fiselor la decontare. Valoric: partile date, iar suma lor e decontarea. Procentual (partile insumeaza 100) si pe cheie (ponderi pozitive): suma de
    /// decontat se imparte proportional, rotunjit, iar diferenta de rotunjire merge pe cea mai mare parte (prima, la egalitate), ca totalul sa fie exact suma.
    /// </summary>
    public static IReadOnlyList<decimal> Allocate(decimal amount, SettlementMethod method, IReadOnlyList<decimal> shares, Func<decimal, decimal> round)
    {
        ArgumentNullException.ThrowIfNull(shares);
        ArgumentNullException.ThrowIfNull(round);
        if (shares.Count == 0 || shares.Any(s => s <= 0m))
        {
            throw new ArgumentException("Partile decontarii sunt pozitive.", nameof(shares));
        }

        if (method == SettlementMethod.Value)
        {
            return [.. shares.Select(round)];
        }

        var weight = shares.Sum();
        if (method == SettlementMethod.Percent && weight != 100m)
        {
            throw new ArgumentException("Procentele decontarii insumeaza 100.", nameof(shares));
        }

        var values = shares.Select(s => round(amount * s / weight)).ToArray();
        var largest = shares.ToList().IndexOf(shares.Max());
        values[largest] += amount - values.Sum();
        return values;
    }

    /// <summary>Suma decontata: la repartizarea valorica, totalul partilor; altfel suma ceruta sau, lipsind, tot ramasul nedecontat.</summary>
    public static decimal SettledAmount(SettlementMethod method, IReadOnlyList<decimal> shares, decimal? requested, decimal remaining, Func<decimal, decimal> round)
    {
        ArgumentNullException.ThrowIfNull(shares);
        ArgumentNullException.ThrowIfNull(round);
        return method == SettlementMethod.Value ? shares.Select(round).Sum() : requested ?? remaining;
    }

    /// <summary>Starea dupa totaluri: nimic decontat = activa, tot = decontata, altfel decontata partial; anularea ramane.</summary>
    public static ConstructionStatus StatusOf(ConstructionStatus current, decimal accumulated, decimal settled) =>
        current == ConstructionStatus.Cancelled ? current
        : settled == 0m ? ConstructionStatus.Active
        : settled >= accumulated ? ConstructionStatus.Settled
        : ConstructionStatus.PartiallySettled;

    /// <summary>Bugetul e depasit cand acumulatul il trece (alerta la depasire, M2 3.5); fara buget nu e alerta.</summary>
    public static bool IsOverBudget(decimal? budget, decimal accumulated) => budget is { } b && accumulated > b;
}
