namespace Erp.Core.Contracts;

/// <summary>Zecimalele unui calcul pe document: pret si cantitate (0–6, din articol sau politica firmei), valoare (2) si rotunjirea.</summary>
public sealed record PrecisionInfo(byte PriceDecimals, byte QuantityDecimals, byte AmountDecimals, MidpointRounding Rounding);

/// <summary>
/// Precizia si rotunjirea (02.01, 3.5 si 6; P7, NET-14): toate calculele de pe documente trec pe aici, interfata nu rotunjeste singura
/// (UI-05). Ierarhia: lista de preturi (cu Vanzarile), articolul, politica firmei. Documentele memoreaza valorile rotunjite; o politica
/// schimbata afecteaza doar documentele noi.
/// </summary>
public interface IPrecisionService
{
    /// <summary>Precizia pentru firma si articol; priceListId se foloseste cand exista listele de preturi (azi ignorat).</summary>
    Task<PrecisionInfo> ResolveAsync(int companyId, int? itemId, int? priceListId, CancellationToken ct);

    decimal RoundPrice(decimal value, PrecisionInfo precision);

    decimal RoundQuantity(decimal value, PrecisionInfo precision);

    /// <summary>Sumele (valoare, TVA, total) cu zecimalele valorii, 2 pentru lei.</summary>
    decimal RoundAmount(decimal value, PrecisionInfo precision);
}

/// <summary>
/// Rotunjirea dupa precizie (P7, NET-14), fara acces la date: singurul loc cu rotunjiri de bani, preturi, cantitati si cursuri. IPrecisionService
/// rotunjeste prin el; calculele fara acces la date (Domain, calculatoarele) il folosesc cu PrecisionInfo primita de la apelant. Testat direct (A10).
/// </summary>
public static class PrecisionRounding
{
    /// <summary>Precizia de stocare a cantitatilor, preturilor, costurilor unitare si coeficientilor (decimal(19,6), SQL-07).</summary>
    public const int StoredDecimals = 6;

    public static decimal Price(decimal value, PrecisionInfo p) => decimal.Round(value, p.PriceDecimals, p.Rounding);

    public static decimal Quantity(decimal value, PrecisionInfo p) => decimal.Round(value, p.QuantityDecimals, p.Rounding);

    public static decimal Amount(decimal value, PrecisionInfo p) => decimal.Round(value, p.AmountDecimals, p.Rounding);

    /// <summary>
    /// Marimea sumei rotunjita, cu semnul pus dupa (core.fn_RoundMagnitude in SQL): pentru valorile cu semn care au o pereche de semn opus cu
    /// care trebuie sa se anuleze. Pe modurile cu directie (in jos, in sus) rotunjirea valorii cu semn ar da un ban diferenta intre cele doua.
    /// </summary>
    public static decimal Magnitude(decimal value, PrecisionInfo p) => value < 0 ? -Amount(-value, p) : Amount(value, p);

    /// <summary>Valoarea unei linii: pretul si cantitatea rotunjite intai, apoi produsul la zecimalele valorii (macheta 07d).</summary>
    public static decimal LineAmount(decimal quantity, decimal price, PrecisionInfo p) => Amount(Quantity(quantity, p) * Price(price, p), p);

    /// <summary>Zecimalele si modul dintr-o PrecisionInfo purtata altfel (de exemplu pretul cu zecimalele liniei si modul firmei).</summary>
    public static decimal Round(decimal value, int decimals, MidpointRounding rounding) => decimal.Round(value, decimals, rounding);

    /// <summary>
    /// La precizia de stocare (6 zecimale, jumatatea departe de zero): cantitatea in unitatea de baza sau partea unei cantitati, costul unitar,
    /// un coeficient. Nu inlocuieste zecimalele politicii acolo unde documentul le cere.
    /// </summary>
    public static decimal Stored(decimal value) => decimal.Round(value, StoredDecimals, MidpointRounding.AwayFromZero);

    /// <summary>
    /// O suma in lei impartita dupa cantitate pe randurile ei (loturile si seriile unei linii); suma partilor e chiar suma data. Se rotunjeste cumulatul, nu fiecare parte:
    /// la 1.000 de serii si 4,00 lei, 400 dintre ele primesc cate un ban, nu ultima toti banii. Modul e fix: aceeasi suma, impartita din nou la reducere sau la
    /// intoarcere, da aceleasi parti.
    /// </summary>
    public static IReadOnlyList<decimal> Shares(decimal amount, IReadOnlyList<decimal> quantities)
    {
        ArgumentNullException.ThrowIfNull(quantities);
        var total = quantities.Sum();
        var (taken, covered) = (0m, 0m);
        var result = new List<decimal>(quantities.Count);
        foreach (var qty in quantities)
        {
            covered += qty;
            var share = (covered == total ? amount : decimal.Round(amount * covered / total, 2, MidpointRounding.AwayFromZero)) - taken;
            result.Add(share);
            taken += share;
        }

        return result;
    }
}

/// <summary>Numarul de zecimale al unei valori primite (validari, fisiere importate); nu rotunjeste nimic.</summary>
public static class DecimalScale
{
    public static bool Fits(decimal value, int decimals) => decimal.Round(value, decimals) == value;
}

/// <summary>
/// Indicatori care nu sunt bani, preturi, cantitati sau cursuri (NET-14 nu se aplica): procente, ponderi, scoruri, greutati, durate. Jumatatea departe de
/// zero; o suma calculata dintr-un indicator se rotunjeste separat, prin PrecisionRounding.
/// </summary>
public static class Indicator
{
    public static decimal Round(decimal value, int decimals) => decimal.Round(value, decimals, MidpointRounding.AwayFromZero);
}
