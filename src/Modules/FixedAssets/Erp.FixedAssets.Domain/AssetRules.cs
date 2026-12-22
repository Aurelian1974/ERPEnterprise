using Erp.Core.Contracts;

namespace Erp.FixedAssets.Domain;

/// <summary>Rezultatul unei verificari a duratei pe un regim (02.15 M1 3.6, exemplul 2.12).</summary>
public enum LifeCheck : byte
{
    InRange = 0,
    /// <summary>Pe TAX in afara intervalului clasei, fara motivul de bun second-hand sau preluat cu amortizare (65001).</summary>
    TaxOutOfRange = 1,
    /// <summary>Pe BOOK/IFRS in afara intervalului: se cere motiv din AssetReason Kind 5 si dreptul FixedAssets.UsefulLife.OutOfRange (65012).</summary>
    ReasonRequired = 2,
}

/// <summary>Restrictiile legale pe regimul fiscal (Codul fiscal art. 28; 02.15 M1 3.6), aplicate peste orice configurare.</summary>
public static class FiscalRules
{
    /// <summary>
    /// Partea deductibila a amortizarii fiscale a unei luni de referinta pe o fisa (02.15 M3 3.6; decizia M3.7 din documentul „Amortizarea contabila vs.
    /// fiscala”): intai plafonul lunar pe bun (art. 28 alin. 14: 1.500 lei la autoturismele M1), aplicat lunii la care se refera amortizarea, apoi cota
    /// nedeductibila a grupei (locuinte de serviciu peste suprafata legala, bunuri nefolosite in activitate). Limita de 50 % de la art. 25 alin. (3) lit. l)
    /// nu se aplica amortizarii. Nedeductibilul = fiscalul minus deductibilul; luna fara amortizare fiscala pozitiva nu se plafoneaza.
    /// </summary>
    public static (decimal Deductible, decimal NonDeductible) TaxDeduction(decimal taxAmount, decimal? monthlyCap, decimal? nonDeductibleShare,
        Func<decimal, decimal> round)
    {
        ArgumentNullException.ThrowIfNull(round);
        var capped = monthlyCap is { } cap && taxAmount > cap ? cap : taxAmount;
        var deductible = nonDeductibleShare is { } share && share > 0m && capped > 0m ? capped - round(capped * share / 100m) : capped;
        return (deductible, taxAmount - deductible);
    }

    /// <summary>Durata fiscala a programelor informatice: „pe o perioada de 3 ani” (art. 28 alin. (9)).</summary>
    public const short SoftwareTaxLifeMonths = 36;

    /// <summary>Plafonul primului an la metoda accelerata (art. 28 alin. (8) lit. a)).</summary>
    public const decimal AcceleratedFirstYearMaxPct = 50m;

    /// <summary>Plafonul primului an la metoda superaccelerata (art. 28 alin. (8^1) lit. a), OUG 8/2026).</summary>
    public const decimal SuperAcceleratedFirstYearMaxPct = 65m;

    /// <summary>Anul punerii in functiune pentru care se poate aplica metoda superaccelerata (art. 28 alin. (8^1)).</summary>
    public const int SuperAcceleratedYear = 2026;

    /// <summary>Profilul accelerat cu primul an peste 50 % este metoda superaccelerata (numai regimul fiscal).</summary>
    public static bool IsSuperAccelerated(DepreciationMethod method, decimal? firstYearPct) =>
        method == DepreciationMethod.Accelerated && firstYearPct > AcceleratedFirstYearMaxPct;

    /// <summary>
    /// Clasa permite metoda superaccelerata: subgrupa 2.1 (echipamente tehnologice, masini, unelte, instalatii de lucru) sau 2.4 (animale si plantatii)
    /// din catalog (art. 28 alin. (8^1)), prin exceptie de la regula categoriei din alin. (5).
    /// </summary>
    public static bool IsSuperAcceleratedClass(string? classificationCode) =>
        classificationCode is { } code && (code is "2.1" or "2.4" || code.StartsWith("2.1.", StringComparison.Ordinal)
            || code.StartsWith("2.4.", StringComparison.Ordinal));

    /// <summary>
    /// True daca metoda e permisa pe TAX: categoria 1 doar liniar; 2 liniar, degresiv, accelerat; 3 liniar sau degresiv; 4 fara amortizare.
    /// Necorporalele (fara clasa din catalog; art. 28 alin. (9), forma consolidata verificata la 13.12.2026): liniar; brevetele de inventie si degresiv
    /// sau accelerat; programele informatice liniar sau degresiv (fara accelerat).
    /// </summary>
    public static bool IsTaxMethodAllowed(DepreciationMethod method, AssetNature nature, FiscalCategory? category,
        IntangibleKind intangible = IntangibleKind.Other)
    {
        if (nature == AssetNature.Intangible)
        {
            return method == DepreciationMethod.Linear
                || (intangible == IntangibleKind.Patent && method is DepreciationMethod.Degressive or DepreciationMethod.Accelerated)
                || (intangible == IntangibleKind.Software && method == DepreciationMethod.Degressive);
        }

        if (nature == AssetNature.Land)
        {
            return method == DepreciationMethod.None;
        }

        return category switch
        {
            FiscalCategory.Buildings => method == DepreciationMethod.Linear,
            FiscalCategory.TechnologicalEquipment => method is DepreciationMethod.Linear or DepreciationMethod.Degressive or DepreciationMethod.Accelerated,
            FiscalCategory.OtherDepreciable => method is DepreciationMethod.Linear or DepreciationMethod.Degressive,
            FiscalCategory.NonDepreciable => method == DepreciationMethod.None,
            // Fara clasa (de exemplu investitie in curs): nu se amortizeaza fiscal.
            null => method == DepreciationMethod.None,
            _ => false,
        };
    }

    /// <summary>
    /// Verifica durata pe un regim fata de intervalul clasei (ani, din catalog). Pe TAX in afara intervalului numai pentru second-hand sau preluat
    /// cu amortizare anterioara (65001); pe celelalte regimuri cere motiv si drept (65012). Fara interval (clasa fara durate) nu se verifica.
    /// </summary>
    public static LifeCheck CheckLife(bool isTaxBook, int lifeMonths, decimal? minLifeYears, decimal? maxLifeYears, bool secondHand = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(lifeMonths);
        if (minLifeYears is null || maxLifeYears is null)
        {
            return LifeCheck.InRange;
        }

        var inRange = lifeMonths >= minLifeYears.Value * 12m && lifeMonths <= maxLifeYears.Value * 12m;
        if (inRange)
        {
            return LifeCheck.InRange;
        }

        return isTaxBook ? (secondHand ? LifeCheck.InRange : LifeCheck.TaxOutOfRange) : LifeCheck.ReasonRequired;
    }

    /// <summary>Durata propusa (3.5 AssetGroupBook): pe TAX maximul clasei, pe celelalte regimuri media intervalului, in luni intregi.</summary>
    public static int? ProposedLifeMonths(bool isTaxBook, decimal? minLifeYears, decimal? maxLifeYears)
    {
        if (minLifeYears is null || maxLifeYears is null)
        {
            return null;
        }

        var years = isTaxBook ? maxLifeYears.Value : (minLifeYears.Value + maxLifeYears.Value) / 2m;
        return (int)Indicator.Round(years * 12m, 0);
    }
}

/// <summary>Politica pentru bunurile sub prag (02.15 M1 3.11 BelowThresholdPolicy).</summary>
public enum BelowThresholdPolicy : byte
{
    InventoryObject = 1,
    FixedAssetIfGroupAllows = 2,
    Ask = 3,
}

/// <summary>Incadrarea propusa a unui bun (02.15 M1 3.10).</summary>
public enum ThresholdOutcome : byte
{
    FixedAsset = 1,
    InventoryObject = 3,
}

/// <summary>Propunerea si motivul ei (cod tehnic stabil, tradus in UI); BelowThreshold marcheaza mijlocul fix intrat sub prag (fisa, M7).</summary>
public sealed record ThresholdDecision(ThresholdOutcome Outcome, bool BelowThreshold, string Reason);

/// <summary>Regulile pragului de incadrare (02.15 M1 3.10), pure: valoarea unui bun fara TVA fata de pragul in vigoare la data documentului.</summary>
public static class ThresholdRules
{
    public const string AboveThreshold = "ABOVE_THRESHOLD";
    public const string BelowThresholdReason = "BELOW_THRESHOLD";
    public const string BelowThresholdGroupPolicy = "BELOW_THRESHOLD_GROUP_POLICY";
    public const string BelowThresholdAsk = "BELOW_THRESHOLD_ASK";
    public const string ShortLife = "SHORT_LIFE";
    public const string IntangibleLongLife = "INTANGIBLE_LONG_LIFE";
    public const string NoThreshold = "NO_THRESHOLD";

    /// <summary>
    /// Peste sau egal cu pragul: mijloc fix. Sub prag: obiect de inventar, cu exceptia politicii 2 pe o grupa care permite (mijloc fix marcat
    /// BelowThreshold). La politica 3 se propune obiect de inventar si intrarea intreaba. Durata de utilizare sub un an: obiect de inventar.
    /// Necorporalele nu au prag: imobilizare daca durata e peste un an.
    /// </summary>
    public static ThresholdDecision Propose(decimal unitValue, decimal? threshold, int? usefulLifeMonths, BelowThresholdPolicy policy,
        bool groupAllowsBelowThreshold, bool intangible = false)
    {
        if (usefulLifeMonths is < 12)
        {
            return new(ThresholdOutcome.InventoryObject, false, ShortLife);
        }

        if (intangible)
        {
            return new(ThresholdOutcome.FixedAsset, false, IntangibleLongLife);
        }

        if (threshold is null)
        {
            return new(ThresholdOutcome.FixedAsset, false, NoThreshold);
        }

        if (unitValue >= threshold.Value)
        {
            return new(ThresholdOutcome.FixedAsset, false, AboveThreshold);
        }

        return policy switch
        {
            BelowThresholdPolicy.FixedAssetIfGroupAllows when groupAllowsBelowThreshold => new(ThresholdOutcome.FixedAsset, true, BelowThresholdGroupPolicy),
            BelowThresholdPolicy.Ask => new(ThresholdOutcome.InventoryObject, false, BelowThresholdAsk),
            _ => new(ThresholdOutcome.InventoryObject, false, BelowThresholdReason),
        };
    }

    /// <summary>True daca intrarea ca mijloc fix a unui bun sub prag e permisa (altfel 65007): politica 2 pe grupa care permite, sau politica 3.</summary>
    public static bool MayEnterBelowThreshold(BelowThresholdPolicy policy, bool groupAllowsBelowThreshold) =>
        policy == BelowThresholdPolicy.Ask || (policy == BelowThresholdPolicy.FixedAssetIfGroupAllows && groupAllowsBelowThreshold);
}
