namespace Erp.Data;

/// <summary>
/// Citirea pe pagini a unei liste intregi, pentru rapoarte si exporturi (SP-10): procedura intoarce cel mult <see cref="Size"/> randuri de dupa ultimul rand
/// citit (keyset), in ordinea listei, iar ajutorul le aduna pana la prima pagina incompleta. Fiecare pagina e o comanda scurta; nicio lista nu se mai
/// opreste la prima pagina fara sa se vada.
/// Limita: paginile nu au un instantaneu comun. Un rand caruia i se schimba cheia ordinii chiar in timpul exportului (data unei ciorne sau sosirea estimata a
/// unui dosar de import) poate lipsi din el sau aparea de doua ori; un document nou, mai recent decat pagina citita, intra in exportul urmator.
/// </summary>
public static class KeysetPages
{
    /// <summary>Cate randuri are o pagina a unui raport.</summary>
    public const int Size = 1000;

    /// <summary>Cate randuri arata un ecran fara numar de pagina din aceeasi lista (SP-10: cel mult 500).</summary>
    public const int Screen = 500;

    /// <param name="page">Citeste o pagina: primeste ultimul rand al paginii dinainte (<c>null</c> la prima) si intoarce cel mult <see cref="Size"/> randuri.</param>
    public static async Task<IReadOnlyList<TRow>> ReadAllAsync<TRow>(Func<TRow?, Task<IEnumerable<TRow>>> page)
        where TRow : class
    {
        ArgumentNullException.ThrowIfNull(page);
        var all = new List<TRow>();
        while (true)
        {
            var before = all.Count;
            all.AddRange(await page(before == 0 ? null : all[^1]).ConfigureAwait(false));
            if (all.Count - before < Size)
            {
                return all;
            }
        }
    }

    /// <summary>Toate paginile (<paramref name="all"/>, pentru rapoarte) sau numai prima, cat arata ecranul; <paramref name="page"/> primeste si cate randuri sa citeasca.</summary>
    public static async Task<IReadOnlyList<TRow>> ReadAsync<TRow>(bool all, Func<TRow?, int, Task<IEnumerable<TRow>>> page)
        where TRow : class
    {
        ArgumentNullException.ThrowIfNull(page);
        return all ? await ReadAllAsync<TRow>(last => page(last, Size)).ConfigureAwait(false) : [.. await page(null, Screen).ConfigureAwait(false)];
    }
}
