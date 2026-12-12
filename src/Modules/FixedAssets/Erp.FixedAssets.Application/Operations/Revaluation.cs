using Erp.Finance.Contracts.Accounting;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Application.Operations;

// Reevaluarea ocazionala (02.15 M4 3.2, 4.4; pasul M4.4): calculatorul in C#, cu rotunjirea firmei (decizia 3 a detalierii M4), si nota ei.

/// <summary>
/// Soldurile unui regim reevaluat (fa.usp_AssetValueChange_RevaluationInputs) si valoarea justa din raport; grupa si conturile ei servesc nota pe grupa
/// din previzualizare (M4.5).
/// </summary>
public sealed record RevaluationInputRow(long LineId, long AssetId, string InventoryNumber, string BookCode, decimal FairValue, decimal GrossValue,
    decimal AccumulatedDepreciation, decimal Impairment, decimal RevaluationReserve, decimal PriorResult, int AssetGroupId = 0, string? AssetGroupCode = null,
    string? AssetAccountCode = null, string? DepreciationAccountCode = null, string? ImpairmentAccountCode = null, string? ReserveAccountCode = null,
    decimal? ReplacementCost = null);

/// <summary>Efectul pe un regim, scris de validare in jurnal (MovementType REVALUATION).</summary>
public sealed record RevaluationBookDelta(long LineId, string BookCode, decimal GrossDelta, decimal DepreciationDelta, decimal ImpairmentDelta,
    decimal ReserveDelta)
{
    /// <summary>Partea care trece prin contul de profit si pierdere: pozitiv venit (7813), negativ cheltuiala (6813).</summary>
    public decimal Result => GrossDelta - DepreciationDelta - ImpairmentDelta - ReserveDelta;
}

/// <summary>Metoda reevaluarii (M1 3.11 RevaluationMethod).</summary>
public static class RevaluationMethods
{
    public const byte Net = 1;
    public const byte Gross = 2;
}

/// <summary>
/// Calculatorul reevaluarii pe un regim:
/// <list type="bullet">
/// <item>deprecierea existenta se inchide in valoarea bruta (29xx = 21x), inaintea diferentei;</item>
/// <item>metoda neta: amortizarea cumulata se elimina (28xx = 21x), valoarea bruta noua = valoarea justa;</item>
/// <item>metoda bruta: valoarea bruta si amortizarea se inmultesc cu indicele valoare justa / valoare neta (bruta rotunjita, amortizarea = bruta -
/// valoarea justa); pe o valoare neta zero se aplica metoda neta;</item>
/// <item>fisa cu valoarea neta zero si costul de inlocuire brut din raport (raspunsul 6 al expertului contabil): valoarea bruta noua = costul de
/// inlocuire, amortizarea = costul de inlocuire - valoarea justa, pe orice metoda;</item>
/// <item>diferenta (valoarea justa - valoarea neta): o crestere recupereaza intai cheltuiala recunoscuta de reevaluarile anterioare (7813), restul in
/// rezerva (105); o scadere consuma intai rezerva fisei, restul pe cheltuiala (6813).</item>
/// </list>
/// Valoarea neta dupa efect e exact valoarea justa.
/// </summary>
public static class RevaluationCalculator
{
    public static RevaluationBookDelta Compute(RevaluationInputRow row, byte method, Func<decimal, decimal> round)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(round);
        var netBefore = row.GrossValue - row.AccumulatedDepreciation - row.Impairment;
        var difference = row.FairValue - netBefore;

        decimal newGross, newDepreciation;
        var grossBase = row.GrossValue - row.Impairment;
        if (netBefore <= 0m && row.ReplacementCost is { } replacement && replacement >= row.FairValue)
        {
            newGross = replacement;
            newDepreciation = replacement - row.FairValue;
        }
        else if (method == RevaluationMethods.Gross && netBefore > 0m)
        {
            newGross = round(grossBase * row.FairValue / netBefore);
            newDepreciation = newGross - row.FairValue;
        }
        else
        {
            newGross = row.FairValue;
            newDepreciation = 0m;
        }

        decimal reserveDelta;
        if (difference >= 0m)
        {
            var recovered = Math.Min(difference, Math.Max(0m, -row.PriorResult));
            reserveDelta = difference - recovered;
        }
        else
        {
            reserveDelta = -Math.Min(-difference, Math.Max(0m, row.RevaluationReserve));
        }

        return new RevaluationBookDelta(row.LineId, row.BookCode, newGross - row.GrossValue, newDepreciation - row.AccumulatedDepreciation, -row.Impairment,
            reserveDelta);
    }

    /// <summary>
    /// Componentele notei pe o linie (regimul BOOK), cate una pe operatie, cu sume pozitive; la stornare cu semn opus. Suma lor pe 21x e variatia
    /// valorii brute.
    /// </summary>
    public static IEnumerable<AccountingComponent> Components(RevaluationBookDelta delta, int assetGroupId, long assetId, string inventoryNumber,
        int? costCenterId, bool reversal)
    {
        ArgumentNullException.ThrowIfNull(delta);
        var sign = reversal ? -1m : 1m;
        var reference = delta.LineId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        AccountingComponent Part(string operation, decimal amount) => new(ValueChangeOperations.RevaluationComponent, sign * amount, sign * amount)
        {
            AssetGroupId = assetGroupId, AssetId = assetId, InventoryNumber = inventoryNumber, OperationTypeCode = operation, CostCenterId = costCenterId,
            SourceLineRef = reference,
        };

        if (delta.DepreciationDelta < 0m)
        {
            yield return Part("REV_DEP_OFF", -delta.DepreciationDelta);
        }
        else if (delta.DepreciationDelta > 0m)
        {
            yield return Part("REV_DEP_ON", delta.DepreciationDelta);
        }

        if (delta.ImpairmentDelta < 0m)
        {
            yield return Part("REV_IMP_OFF", -delta.ImpairmentDelta);
        }

        if (delta.ReserveDelta > 0m)
        {
            yield return Part("REV_RESERVE_UP", delta.ReserveDelta);
        }
        else if (delta.ReserveDelta < 0m)
        {
            yield return Part("REV_RESERVE_DOWN", -delta.ReserveDelta);
        }

        if (delta.Result > 0m)
        {
            yield return Part("REV_GAIN", delta.Result);
        }
        else if (delta.Result < 0m)
        {
            yield return Part("REV_LOSS", -delta.Result);
        }
    }
}
