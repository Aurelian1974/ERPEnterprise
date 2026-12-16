namespace Erp.Core.Contracts;

/// <summary>
/// Plaja valorilor primite in cereri (la citire, DecimalText) si a celor calculate din ele: cea a coloanelor decimal(19,6). Fara limita, produsul a doua valori uriase sau
/// impartirea la una infima ar depasi tipul decimal si ar da 500 in loc de 400 (NET-10).
/// </summary>
public static class PreviewLimits
{
    private const decimal Max = 10_000_000_000_000m;

    /// <summary>Marimea incape in plaja, oricate zecimale are; pentru valori calculate sau rotunjite mai tarziu.</summary>
    public static bool Fits(decimal value) => Math.Abs(value) < Max;

    public static bool Accepts(decimal value) => value is >= 0m and < Max && decimal.Round(value, 6) == value;
}
