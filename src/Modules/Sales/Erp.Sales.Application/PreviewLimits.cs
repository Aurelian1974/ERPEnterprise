namespace Erp.Sales.Application;

/// <summary>
/// Plaja valorilor primite de previzualizari: cea a coloanelor decimal(19,6). Fara limita, produsul a doua valori uriase sau
/// impartirea la una infima ar depasi tipul decimal si ar da 500 in loc de 400 (NET-10).
/// </summary>
internal static class PreviewLimits
{
    private const decimal Max = 10_000_000_000_000m;

    public static bool Accepts(decimal value) => value is >= 0m and < Max && decimal.Round(value, 6) == value;
}
