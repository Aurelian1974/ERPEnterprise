using Erp.Core.Contracts;
using Erp.Finance.Domain.Settlement;

namespace Erp.Finance.Tests.Domain;

/// <summary>TVA la incasare pe cote (02.02, F3 3.7; R207): cat e exigibil pe fiecare document si cota, din starea facturii.</summary>
[Trait("Criteriu", "02.02-F3-3.7")]
public sealed class CollectionVatLedgerTests
{
    private const long Invoice = 1;
    private const long Note = 2;
    private static readonly VatRateKey Standard = new("L-S21", "S21", 21m);
    private static readonly VatRateKey Reduced = new("L-S11", "R11", 11m);
    private static readonly CollectionVatDocument TwoRates = Document(Invoice, 0, (Standard, 100m, 21m, 21m), (Reduced, 100m, 11m, 11m));

    [Fact]
    public void Each_payment_takes_its_share_of_every_rate_and_the_last_one_takes_what_is_left()
    {
        Assert.Equal([(Invoice, Standard, new VatAmounts(25m, 5.25m, 5.25m)), (Invoice, Reduced, new VatAmounts(25m, 2.75m, 2.75m))], Exigible(TwoRates, 232m, [], Paid(1, 58m)));

        // Trei transe de 77,33 + 77,33 + 77,34: rotunjirile primelor doua se duc in ultima.
        Assert.Equal([(Invoice, Standard, new VatAmounts(100m, 21m, 21m)), (Invoice, Reduced, new VatAmounts(100m, 11m, 11m))],
            Exigible(TwoRates, 232m, [], Paid(1, 77.33m), Paid(2, 77.33m), Paid(3, 77.34m)));
    }

    [Fact]
    public void A_credit_note_lowers_the_pending_vat_of_its_own_rate_and_only_the_rest_is_due_on_the_note()
    {
        var note = Document(Note, 2, (Standard, -100m, -21m, -21m));

        // Dupa plata de 58: din 21% mai sunt amanate 75 + 15,75, iar nota are 100 + 21.
        Assert.Equal(
        [
            (Invoice, Standard, new VatAmounts(25m, 5.25m, 5.25m)), (Invoice, Reduced, new VatAmounts(25m, 2.75m, 2.75m)), (Note, Standard, new VatAmounts(-25m, -5.25m, -5.25m)),
        ], Exigible(TwoRates, 232m, [note], Paid(1, 58m), Reversal(3, 121m)));

        // Neplatita: nota scade tot din neexigibil, deci nimic exigibil; apoi plata restului face exigibila numai cota ramasa.
        Assert.Empty(Exigible(TwoRates, 232m, [note], Reversal(3, 121m)));
        Assert.Equal([(Invoice, Reduced, new VatAmounts(100m, 11m, 11m))], Exigible(TwoRates, 232m, [note], Reversal(3, 121m), Paid(4, 111m)));

        // Stornarea integrala: nota si alocarea ei pot avea acelasi moment; nota se ia intai, altfel alocarea ar face exigibila toata factura.
        Assert.Empty(Exigible(TwoRates, 232m, [Document(Note, 2, (Standard, -100m, -21m, -21m), (Reduced, -100m, -11m, -11m))], Reversal(2, 232m)));

        // Dupa ce factura e platita, tot TVA-ul notei e exigibil cu minus.
        Assert.Equal((Note, Standard, new VatAmounts(-100m, -21m, -21m)), Exigible(TwoRates, 232m, [note], Paid(1, 232m)).Last());
    }

    [Fact]
    public void The_allocation_of_a_credit_note_is_no_payment_unless_it_closes_the_invoice()
    {
        var note = Document(Note, 2, (Reduced, -100m, -11m, -11m));

        // Platita cu 121 din 232, inchisa de nota de 111: ce a ramas din 21% devine exigibil odata cu ea.
        var closed = Exigible(TwoRates, 232m, [note], Paid(1, 121m), Reversal(3, 111m));
        Assert.Equal(new VatAmounts(100m, 21m, 21m), Sum(closed, Standard));
        Assert.Equal(VatAmounts.Zero, Sum(closed, Reduced));

        // Cu alocarea notei desfacuta, factura e din nou deschisa, deci restul de 21% asteapta iar.
        Assert.Equal(new VatAmounts(52.16m, 10.95m, 10.95m), Sum(Exigible(TwoRates, 232m, [note], Paid(1, 121m)), Standard));
    }

    [Fact]
    public void Lines_of_the_same_rate_with_different_deductibility_end_with_exactly_the_line_left()
    {
        // Doua linii de 100 + 21, una dedusa integral, alta pe jumatate; platita pe jumatate, apoi nota pe linia dedusa integral inchide factura.
        var key = new VatRateKey("A-S21", "S21", 21m);
        var invoice = Document(Invoice, 0, (key, 200m, 42m, 31.5m));
        var note = Document(Note, 2, (key, -100m, -21m, -21m));

        Assert.Equal(new VatAmounts(100m, 21m, 10.5m), Sum(Exigible(invoice, 242m, [note], Paid(1, 121m), Reversal(3, 121m)), key));
        Assert.Equal(new VatAmounts(100m, 21m, 10.5m), Sum(Exigible(invoice, 242m, [note], Paid(1, 80.67m), Reversal(3, 121m), Paid(4, 40.33m)), key));
        // Avansul regularizat pe aceeasi cota, dedus altfel: baza si TVA-ul randului 0, TVA-ul dedus nu.
        Assert.Equal(new VatAmounts(0m, 0m, -5.25m), Sum(Exigible(Document(Invoice, 0, (key, 0m, 0m, -10.5m)), 100m, [], Paid(1, 50m)), key));
    }

    [Fact]
    public void A_negative_invoice_and_a_negative_rate_keep_their_signs()
    {
        var negative = Document(Invoice, 0, (Standard, -50m, -10.5m, -10.5m));
        Assert.Equal([(Invoice, Standard, new VatAmounts(-25m, -5.25m, -5.25m))], Exigible(negative, -60.5m, [], Paid(1, 30.25m)));

        // Avans regularizat pe alta cota: 100 + 21 si -20 - 2,20; nota pe linia de avans creste neexigibilul total, dar numai pe cota ei.
        var settled = Document(Invoice, 0, (Standard, 100m, 21m, 21m), (Reduced, -20m, -2.2m, -2.2m));
        var note = Document(Note, 2, (Reduced, 20m, 2.2m, 2.2m));
        Assert.Empty(Exigible(settled, 98.8m, [note]));
        Assert.Equal([(Invoice, Standard, new VatAmounts(100m, 21m, 21m))], Exigible(settled, 98.8m, [note], Paid(3, 98.8m)));
    }

    [Fact]
    public void A_rate_missing_from_the_invoice_waits_for_the_payments_only_in_the_sense_of_the_invoice()
    {
        // Nota care corecteaza cota: -100 - 21 (21%) si +100 + 11 (11%); factura avea numai 21%.
        var invoice = Document(Invoice, 0, (Standard, 100m, 21m, 21m));
        var correction = Document(Note, 2, (Standard, -100m, -21m, -21m), (Reduced, 100m, 11m, 11m));
        Assert.Empty(Exigible(invoice, 121m, [correction], Reversal(3, 10m)));
        Assert.Equal([(Note, Reduced, new VatAmounts(100m, 11m, 11m))], Exigible(invoice, 121m, [correction], Reversal(3, 10m), Paid(4, 111m)));
        // Factura platita deja: corectia nu mai are ce astepta.
        Assert.Equal([(Invoice, Standard, new VatAmounts(100m, 21m, 21m)), (Note, Standard, new VatAmounts(-100m, -21m, -21m)), (Note, Reduced, new VatAmounts(100m, 11m, 11m))],
            Exigible(invoice, 121m, [correction], Paid(1, 121m)));

        // Reducerea pe o cota pe care factura nu o are nu are din ce sa scada; la fel nota unei facturi fara randuri amanate.
        Assert.Equal([(Note, Reduced, new VatAmounts(-10m, -1.1m, -1.1m))], Exigible(invoice, 121m, [Document(Note, 2, (Reduced, -10m, -1.1m, -1.1m))]));
        Assert.Equal([(Note, Standard, new VatAmounts(100m, 21m, 21m))], Exigible(Document(Invoice, 0), 121m, [Document(Note, 2, (Standard, 100m, 21m, 21m))]));
    }

    [Fact]
    public void The_shares_are_rounded_with_the_policy_of_the_company_on_their_size()
    {
        var down = TestPrecision.Default with { Rounding = MidpointRounding.ToZero };
        var negative = Document(Invoice, 0, (Standard, -100m, -21m, -21m));

        // O treime: 33,333 si 7,00; doua treimi din 11: 7,333. La factura negativa, aceleasi marimi.
        Assert.Equal(new VatAmounts(66.66m, 7.33m, 7.33m), CollectionVatLedger.Exigible(TwoRates, 232m, [], [Paid(1, 154.66m)], down)[(Invoice, Reduced)]);
        Assert.Equal(new VatAmounts(-66.66m, -13.99m, -13.99m), CollectionVatLedger.Exigible(negative, -121m, [], [Paid(1, 80.66m)], down)[(Invoice, Standard)]);
    }

    [Fact]
    public void Only_the_difference_from_what_was_already_written_is_left_to_write()
    {
        Dictionary<(long, VatRateKey), VatAmounts> target = new() { [(Invoice, Standard)] = new(50m, 10.5m, 10.5m), [(Invoice, Reduced)] = new(10m, 1.1m, 1.1m) };
        Dictionary<(long, VatRateKey), VatAmounts> written = new()
        {
            [(Invoice, Standard)] = new(25m, 5.25m, 5.25m), [(Invoice, Reduced)] = new(10m, 1.1m, 1.1m), [(Note, Standard)] = new(-5m, -1.05m, -1.05m),
        };

        Assert.Equal([new ExigibleVat(Invoice, Standard, new(25m, 5.25m, 5.25m)), new ExigibleVat(Note, Standard, new(5m, 1.05m, 1.05m))],
            CollectionVatLedger.Difference(target, written));
    }

    /// <summary>Partea unei note pe o factura fara randuri pe cote (R160): suma se imparte pe cotele liniilor ei, cu restul de rotunjire pe primul rand.</summary>
    [Fact]
    public void An_amount_due_as_a_whole_is_spread_on_the_rates_of_the_lines()
    {
        var exempt = new VatRateKey("L-SC", "SC", 0m);
        VatRateAmounts standard = Row(Standard, -100m, -21m), reduced = Row(Reduced, -100m, -11m), free = Row(exempt, -50m, 0m);

        // Toata nota: exact liniile ei, si cele scutite. Baza totala 0 (avans regularizat) nu opreste impartirea.
        Assert.Equal([standard, reduced, free], CollectionVatLedger.Spread([free, reduced, standard], -250m, -32m, TestPrecision.Default));
        VatRateAmounts advance = Row(Reduced, 100m, 11m);
        Assert.Equal([standard, advance], CollectionVatLedger.Spread([standard, advance], 0m, -10m, TestPrecision.Default));

        // 10 din 32 de lei TVA, deci si 10/32 din fiecare baza; restul de rotunjire e pe randul cu TVA-ul cel mai mare.
        Assert.Equal([Row(Standard, -31.24m, -6.56m), Row(Reduced, -31.25m, -3.44m), Row(exempt, -15.63m, 0m)],
            CollectionVatLedger.Spread([reduced, standard, free], -78.12m, -10m, TestPrecision.Default));

        // Fara TVA: baza dupa baza randurilor; fara nimic de impartit, niciun rand.
        Assert.Equal([Row(exempt, -20m, 0m)], CollectionVatLedger.Spread([free], -20m, 0m, TestPrecision.Default));
        Assert.Empty(CollectionVatLedger.Spread([], -20m, 0m, TestPrecision.Default));
        Assert.Empty(CollectionVatLedger.Spread([standard, Row(Standard, 100m, 21m)], -20m, -4.20m, TestPrecision.Default));
        Assert.Empty(CollectionVatLedger.Spread([standard], 0m, 0m, TestPrecision.Default));
    }

    private static VatRateAmounts Row(VatRateKey key, decimal taxBase, decimal vat) => new(key, new VatAmounts(taxBase, vat, vat));

    private static CollectionVatDocument Document(long id, int minute, params (VatRateKey Key, decimal Base, decimal Vat, decimal OnCollection)[] rates) =>
        new(id, At(minute), [.. rates.Select(r => new VatRateAmounts(r.Key, new VatAmounts(r.Base, r.Vat, r.OnCollection)))]);

    /// <summary>Minutul alocarii e si Id-ul ei: nota e inregistrata in minutul 2, deci alocarea 1 e dinaintea ei, iar 3 si 4 dupa.</summary>
    private static CollectionVatAllocation Paid(int minute, decimal amount) => new(minute, At(minute), amount, false);

    private static CollectionVatAllocation Reversal(int minute, decimal amount) => new(minute, At(minute), amount, true);

    private static DateTime At(int minute) => new(2026, 10, 5, 10, minute, 0, DateTimeKind.Utc);

    private static List<(long, VatRateKey, VatAmounts)> Exigible(CollectionVatDocument invoice, decimal amount, CollectionVatDocument[] notes,
        params CollectionVatAllocation[] allocations) =>
        // Ordinea din liste nu conteaza: se iau dupa momentul inregistrarii.
        [.. CollectionVatLedger.Exigible(invoice, amount, notes, allocations.Reverse(), TestPrecision.Default).OrderBy(e => e.Key.OpenItemId).ThenByDescending(e => e.Key.Key.VatRatePercent)
            .Select(e => (e.Key.OpenItemId, e.Key.Key, e.Value))];

    private static VatAmounts Sum(IEnumerable<(long, VatRateKey Key, VatAmounts Amounts)> due, VatRateKey key) =>
        due.Where(d => d.Key == key).Aggregate(VatAmounts.Zero, (sum, d) => sum.Plus(d.Amounts));
}
