using System.Globalization;

namespace Erp.Core.Contracts;

/// <summary>
/// Zecimalele care circula ca text invariant (NET-25: sume, preturi, cantitati, cursuri), citite inapoi in <c>decimal</c> intr-un singur fel.
/// Formatarea ramane la ajutoarele modulelor (zecimalele difera pe tip de valoare).
/// </summary>
public static class TextDecimal
{
    private const NumberStyles Strict = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;

    /// <summary>Textul invariant scris de server (un raspuns, un total, o tiparitura), recitit; arunca la un text care nu e numar.</summary>
    public static decimal Parse(string value) => decimal.Parse(value, NumberStyles.Number, CultureInfo.InvariantCulture);

    /// <summary>
    /// Perechea lui <see cref="Parse"/> care nu arunca: aceeasi forma larga (spatii la capete, separator de mii), pentru un text invariant care poate
    /// sa nu fie numar. O valoare primita pentru o coloana se citeste cu forma stricta de mai jos.
    /// </summary>
    public static bool TryParseNumber(string? value, out decimal result) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out result);

    /// <summary>Forma stricta a unei valori primite: semn optional, cifre, punct zecimal; fara spatii si fara separator de mii.</summary>
    public static bool TryParse(string? value, out decimal result) => decimal.TryParse(value, Strict, CultureInfo.InvariantCulture, out result);

    /// <summary>
    /// O valoare primita pentru o coloana: textul fara spatiile de la capete, in forma stricta, cu cel mult <paramref name="maxDecimals"/> zecimale si
    /// marimea sub <paramref name="limit"/> (plaja coloanei). Golul si <c>null</c> nu sunt valori. La refuz, <paramref name="result"/> e 0 pentru un text
    /// care nu e numar si numarul citit pentru unul cu prea multe zecimale sau prea mare: se foloseste numai dupa un raspuns <c>true</c>.
    /// </summary>
    public static bool TryParse(string? value, int maxDecimals, decimal limit, out decimal result)
    {
        result = 0;
        var text = value?.Trim();
        return !string.IsNullOrEmpty(text)
            && TryParse(text, out result)
            && DecimalScale.Fits(result, maxDecimals)
            && Math.Abs(result) < limit;
    }
}
