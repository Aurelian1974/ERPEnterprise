using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Erp.Core.Contracts;

namespace Erp.FixedAssets.Application;

/// <summary>
/// Sumele si cantitatile din raspunsurile mijloacelor fixe ca text invariant (UI-05; plan 5.1, E19): UI-ul le afiseaza fara calcule cu number.
/// Sumele cu doua zecimale: sunt memorate asa, deci formatul doar le scrie (o valoare derivata afisata cu mai multe zecimale o scurteaza formatul,
/// cu jumatatea departe de zero, fara sa intre in vreun calcul), cantitatile si preturile fara zerourile de la coada.
/// </summary>
public static class FaAmounts
{
    public static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    [return: NotNullIfNotNull(nameof(value))]
    public static string? Money(decimal? value) => value is { } v ? Money(v) : null;

    public static string Qty(decimal value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    [return: NotNullIfNotNull(nameof(value))]
    public static string? Qty(decimal? value) => value is { } v ? Qty(v) : null;

    /// <summary>Textul unui raspuns FA inapoi in decimal (exporturile care refolosesc interogarile ecranului).</summary>
    public static decimal Parse(string value) => TextDecimal.Parse(value);
}
