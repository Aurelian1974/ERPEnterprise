namespace Erp.FixedAssets.Domain;

/// <summary>Starea fisei (02.15 M2 3.1; 0 Ciorna e precizarea M2.1: fisa unei intrari nevalidate, fara numar de inventar).</summary>
public enum AssetStatus : byte
{
    Draft = 0,
    AwaitingCommissioning = 1,
    InService = 2,
    Conserved = 3,
    FullyDepreciated = 4,
    Composed = 7,
    Disposed = 8,
    Cancelled = 9,
}

/// <summary>Tipurile de miscare din jurnalul valorilor (fa.AssetLedger, M2 2 regula 2).</summary>
public static class AssetMovementTypes
{
    public const string Intake = "INTAKE";
    public const string Adjust = "ADJUST";
    public const string Depreciation = "DEPRECIATION";
    public const string Improvement = "IMPROVEMENT";
    public const string Impairment = "IMPAIRMENT";
    public const string Revaluation = "REVALUATION";
    public const string Disposal = "DISPOSAL";
    public const string Reclass = "RECLASS";
    public const string Transfer = "TRANSFER";
    public const string Compose = "COMPOSE";
}

/// <summary>Ziua de lucru a firmei (Europe/Bucharest), pentru datele implicite ale documentelor.</summary>
public static class BusinessDay
{
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Bucharest");

    public static DateOnly Today(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), Zone).DateTime);
    }
}

/// <summary>Regulile registrului (02.15 M2 2), pure.</summary>
public static class RegisterRules
{
    /// <summary>
    /// O linie de achizitie cu mai multe bucati se desface in fise de cantitate 1 (M2 2 regula 1): fiecare bucata primeste valoarea unitara rotunjita,
    /// iar diferenta de rotunjire merge pe ultima (100,00 pe 3 bucati = 33,33 / 33,33 / 33,34, M2-A3). Rotunjirea vine din IPrecisionService.
    /// </summary>
    public static IReadOnlyList<decimal> SplitValue(decimal total, int pieces, Func<decimal, decimal> round)
    {
        ArgumentNullException.ThrowIfNull(round);
        ArgumentOutOfRangeException.ThrowIfLessThan(pieces, 1);
        var unit = round(total / pieces);
        var values = Enumerable.Repeat(unit, pieces).ToArray();
        values[^1] = total - unit * (pieces - 1);
        return values;
    }

    /// <summary>
    /// Amortizarea preluata pe un regim (preluare initiala, bun second-hand, transfer in grup) e valida daca nu depaseste valoarea de intrare, iar lunile
    /// anterioare nu depasesc durata totala (65111).
    /// </summary>
    public static bool IsPriorDepreciationValid(decimal intakeValue, decimal priorDepreciation, int usefulLifeMonths, int priorMonths) =>
        priorDepreciation >= 0 && priorMonths >= 0 && priorDepreciation <= intakeValue && priorMonths <= usefulLifeMonths;

    /// <summary>Prima zi a lunii (PeriodDate din jurnal).</summary>
    public static DateOnly PeriodOf(DateOnly date) => new(date.Year, date.Month, 1);
}
