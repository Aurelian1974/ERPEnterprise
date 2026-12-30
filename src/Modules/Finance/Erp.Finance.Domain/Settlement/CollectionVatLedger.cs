using Erp.Core.Contracts;

namespace Erp.Finance.Domain.Settlement;

/// <summary>Cheia unui rand de TVA: tipul de operatiune si cota, ca in registrul de TVA (C4 3.1).</summary>
public sealed record VatRateKey(string OperationTypeCode, string VatRateCode, decimal VatRatePercent);

/// <summary>
/// Sumele unui rand de TVA, in lei, in sensul documentului (negative pe nota de credit): baza, tot TVA-ul si TVA-ul trecut pe 4428 (OnCollection), care la
/// factura de furnizor e numai partea dedusa (R131).
/// </summary>
public sealed record VatAmounts(decimal Base, decimal Vat, decimal OnCollection)
{
    public static VatAmounts Zero { get; } = new(0m, 0m, 0m);

    public VatAmounts Plus(VatAmounts other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return new(Base + other.Base, Vat + other.Vat, OnCollection + other.OnCollection);
    }

    public VatAmounts Minus(VatAmounts other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return new(Base - other.Base, Vat - other.Vat, OnCollection - other.OnCollection);
    }
}

/// <summary>Un rand amanat la incasare al unui document: cheia lui si sumele.</summary>
public sealed record VatRateAmounts(VatRateKey Key, VatAmounts Amounts);

/// <summary>Factura sau o nota de credit a ei, cu randurile amanate la incasare; CreatedAt, momentul inregistrarii partidei.</summary>
public sealed record CollectionVatDocument(long OpenItemId, DateTime CreatedAt, IReadOnlyList<VatRateAmounts> Rates);

/// <summary>O alocare activa a facturii: suma stinsa din ea si daca o face o nota de credit a ei (IsReversal), nu o plata.</summary>
public sealed record CollectionVatAllocation(long Id, DateTime CreatedAt, decimal Amount, bool IsReversal);

/// <summary>TVA-ul devenit exigibil la o operatiune, pe documentul si cheia randului.</summary>
public sealed record ExigibleVat(long OpenItemId, VatRateKey Key, VatAmounts Amounts);

/// <summary>
/// TVA la incasare pe cote (F3 3.7, R207), ca functie pura: cat a devenit exigibil din fiecare rand al facturii si al notelor ei, socotit din starea lor.
/// Plata face exigibila, din fiecare rand, aceeasi parte ca partea din rest pe care o stinge, iar cea care inchide factura, tot ce a ramas. Nota de credit
/// scade neexigibilul randului ei; ce il depaseste devine exigibil cu semn opus, pe nota (Codul fiscal art. 282 alin. (10), R130). Alocarea notei nu e plata,
/// dar daca ea inchide factura, ce a mai ramas de incasat s-a incasat deja: restul devine exigibil.
/// Dupa fiecare operatiune, ce s-a scris se compara cu socoteala din stare, deci nu conteaza ordinea platilor, a notelor si a desfacerilor.
/// </summary>
public sealed class CollectionVatLedger
{
    private readonly Dictionary<VatRateKey, Row> rows = [];
    private readonly Dictionary<(long OpenItemId, VatRateKey Key), VatAmounts> exigible = [];
    private readonly CollectionVatDocument invoice;
    private readonly int invoiceSign;
    private readonly PrecisionInfo precision;
    private decimal open;

    private CollectionVatLedger(CollectionVatDocument invoice, decimal amount, PrecisionInfo precision)
    {
        this.invoice = invoice;
        this.precision = precision;
        open = Math.Abs(amount);
        invoiceSign = Math.Sign(amount);
        foreach (var rate in invoice.Rates)
        {
            rows[rate.Key] = new Row(invoice.OpenItemId, rate.Amounts, rate.Amounts);
        }
    }

    /// <summary>
    /// O suma devenita exigibila la un document fara randuri pe cote pe partida, impartita pe cotele liniilor lui: aceeasi parte din fiecare rand, cat e TVA-ul
    /// exigibil din TVA-ul documentului (fara TVA: baza exigibila din baza lui). Restul de rotunjire merge pe randul cu TVA-ul cel mai mare; randurile ramase la 0
    /// lipsesc. Randurile care nu spun nimic despre suma (fara niciuna sau cu totalul 0) nu o pot imparti: niciun rand.
    /// </summary>
    public static IReadOnlyList<VatRateAmounts> Spread(IReadOnlyList<VatRateAmounts> rates, decimal baseRon, decimal vatRon, PrecisionInfo precision)
    {
        ArgumentNullException.ThrowIfNull(rates);
        ArgumentNullException.ThrowIfNull(precision);
        var total = rates.Aggregate(VatAmounts.Zero, (sum, r) => sum.Plus(r.Amounts));
        var (due, whole) = total.Vat != 0m ? (vatRon, total.Vat) : (baseRon, total.Base);
        if (whole == 0m)
        {
            return [];
        }

        var parts = rates.OrderByDescending(r => Math.Abs(r.Amounts.Vat)).Select(r => (r.Key, Base: PrecisionRounding.Amount(r.Amounts.Base * due / whole, precision),
            Vat: PrecisionRounding.Amount(r.Amounts.Vat * due / whole, precision))).ToList();
        var (restBase, restVat) = (baseRon - parts.Sum(p => p.Base), vatRon - parts.Sum(p => p.Vat));
        return [.. parts.Select((p, i) => i == 0 ? (p.Key, Base: p.Base + restBase, Vat: p.Vat + restVat) : p).Where(p => p.Base != 0m || p.Vat != 0m)
            .Select(p => new VatRateAmounts(p.Key, new VatAmounts(p.Base, p.Vat, p.Vat)))];
    }

    /// <summary>Neexigibilul unui rand; Owner = documentul pe care se scrie cand devine exigibil, Total = semnul din care se scade.</summary>
    private sealed record Row(long Owner, VatAmounts Total, VatAmounts Pending);

    /// <summary>
    /// Tot ce trebuie sa fie exigibil acum pe fiecare document si cheie. <paramref name="amount"/> e valoarea facturii in sensul documentului (negativa la factura
    /// cu total negativ), in moneda ei, ca sumele alocarilor.
    /// </summary>
    public static IReadOnlyDictionary<(long OpenItemId, VatRateKey Key), VatAmounts> Exigible(CollectionVatDocument invoice, decimal amount,
        IEnumerable<CollectionVatDocument> notes, IEnumerable<CollectionVatAllocation> allocations, PrecisionInfo precision)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(precision);
        var ledger = new CollectionVatLedger(invoice, amount, precision);
        // In ordinea inregistrarii; nota se inregistreaza inaintea alocarii ei, in aceeasi tranzactie.
        var steps = notes.Select(n => (n.CreatedAt, Order: 0, n.OpenItemId, Apply: (Action)(() => ledger.Credit(n))))
            .Concat(allocations.Select(a => (a.CreatedAt, Order: 1, a.Id, Apply: (Action)(() => ledger.Allocate(a)))));
        foreach (var step in steps.OrderBy(s => s.CreatedAt).ThenBy(s => s.Order).ThenBy(s => s.Item3))
        {
            step.Apply();
        }

        return ledger.exigible;
    }

    /// <summary>Ce mai e de scris: starea ceruta minus ce s-a scris deja; randurile fara diferenta lipsesc.</summary>
    public static IReadOnlyList<ExigibleVat> Difference(IReadOnlyDictionary<(long OpenItemId, VatRateKey Key), VatAmounts> target,
        IReadOnlyDictionary<(long OpenItemId, VatRateKey Key), VatAmounts> written)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(written);
        return [.. target.Keys.Union(written.Keys)
            .Select(k => new ExigibleVat(k.OpenItemId, k.Key, target.GetValueOrDefault(k, VatAmounts.Zero).Minus(written.GetValueOrDefault(k, VatAmounts.Zero))))
            .Where(e => e.Amounts != VatAmounts.Zero)];
    }

    private void Allocate(CollectionVatAllocation allocation)
    {
        var closes = allocation.Amount >= open;
        if (!allocation.IsReversal || closes)
        {
            foreach (var (key, row) in rows.ToList())
            {
                var part = closes ? row.Pending
                    : new VatAmounts(Part(row.Pending.Base, allocation.Amount), Part(row.Pending.Vat, allocation.Amount), Part(row.Pending.OnCollection, allocation.Amount));
                Add(row.Owner, key, part);
                rows[key] = row with { Pending = row.Pending.Minus(part) };
            }
        }

        open = closes ? 0m : open - allocation.Amount;
    }

    private decimal Part(decimal pending, decimal paid) => PrecisionRounding.Magnitude(pending * paid / open, precision);

    private void Credit(CollectionVatDocument note)
    {
        foreach (var (key, amounts) in note.Rates)
        {
            if (rows.TryGetValue(key, out var row))
            {
                var left = new VatAmounts(Left(row.Pending.Base, amounts.Base, row.Total.Base), Left(row.Pending.Vat, amounts.Vat, row.Total.Vat),
                    Left(row.Pending.OnCollection, amounts.OnCollection, row.Total.OnCollection));
                Add(note.OpenItemId, key, amounts.Plus(row.Pending).Minus(left));
                rows[key] = row with { Pending = left };
            }
            else if (invoice.Rates.Count > 0 && open > 0 && Math.Sign(amounts.OnCollection) == invoiceSign)
            {
                // Cota care lipseste de pe factura, in sensul ei (nota care corecteaza cota): se incaseaza odata cu restul facturii, dar e randul notei.
                rows[key] = new Row(note.OpenItemId, amounts, amounts);
            }
            else
            {
                Add(note.OpenItemId, key, amounts);
            }
        }
    }

    /// <summary>
    /// Neexigibilul ramas dupa nota, la o suma: scade cu nota, dar nu trece de 0; cu nota in acelasi sens, creste. Factura inchisa nu mai are ce amana.
    /// </summary>
    private decimal Left(decimal pending, decimal note, decimal total) =>
        open > 0 && Math.Sign(pending + note) == Math.Sign(total) ? pending + note : 0m;

    private void Add(long openItemId, VatRateKey key, VatAmounts amounts)
    {
        if (amounts != VatAmounts.Zero)
        {
            exigible[(openItemId, key)] = exigible.GetValueOrDefault((openItemId, key), VatAmounts.Zero).Plus(amounts);
        }
    }
}
