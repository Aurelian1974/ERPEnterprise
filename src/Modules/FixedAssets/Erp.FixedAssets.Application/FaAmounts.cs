using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Erp.FixedAssets.Application;

/// <summary>
/// Sumele si cantitatile din raspunsurile mijloacelor fixe ca text invariant (UI-05; plan 5.1, E19): UI-ul le afiseaza fara calcule cu number.
/// Sumele cu doua zecimale (rotunjire AwayFromZero, ca RegisterMoney), cantitatile si preturile fara zerourile de la coada.
/// </summary>
public static class FaAmounts
{
    public static string Money(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture);

    [return: NotNullIfNotNull(nameof(value))]
    public static string? Money(decimal? value) => value is { } v ? Money(v) : null;

    public static string Qty(decimal value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    [return: NotNullIfNotNull(nameof(value))]
    public static string? Qty(decimal? value) => value is { } v ? Qty(v) : null;

    /// <summary>Textul unui raspuns FA inapoi in decimal (exporturile care refolosesc interogarile ecranului).</summary>
    public static decimal Parse(string value) => decimal.Parse(value, NumberStyles.Number, CultureInfo.InvariantCulture);
}
