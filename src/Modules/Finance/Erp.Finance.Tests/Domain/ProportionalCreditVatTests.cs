using Erp.Core.Contracts;
using Erp.Finance.Domain.Settlement;

namespace Erp.Finance.Tests.Domain;

/// <summary>Notele de credit ale facturilor cu TVA la incasare fara randuri pe cote (02.02, F3 3.7; R130, R161): cat fac exigibil, din starea facturii.</summary>
[Trait("Criteriu", "02.02-F3-3.7")]
public sealed class ProportionalCreditVatTests
{
    private static readonly PrecisionInfo Precision = new(2, 2, 2, MidpointRounding.AwayFromZero);

    [Fact]
    public void A_credit_note_takes_the_pending_vat_first_and_only_the_rest_is_due_with_its_share_of_the_base()
    {
        // Neplatita: nimic exigibil; platita: tot; platita trei sferturi: 10,50 din cei 21 ai notei, cu jumatate din baza.
        Assert.Equal(new CreditedVat(0m, 0m), Due(42m, new(42m, 200m), New(21m, 100m)));
        Assert.Equal(new CreditedVat(21m, 100m), Due(42m, new(0m, 0m), New(21m, 100m)));
        Assert.Equal(new CreditedVat(10.50m, 50m), Due(42m, new(10.50m, 50m), New(21m, 100m)));
        // Baza se rotunjeste numai cand partea e partiala: 33,33 x 5 / 7.
        Assert.Equal(new CreditedVat(5m, 23.81m), Due(42m, new(2m, 0m), New(7m, 33.33m)));
    }

    [Fact]
    public void The_notes_take_the_pending_vat_in_their_order_and_the_one_that_takes_exactly_the_rest_is_marked()
    {
        var due = ProportionalCreditVat.Exigible(42m, new(21m, 100m), [New(21m, 100m), new ProportionalCreditNote(2, new(10.50m, 50m), null)], Precision);

        Assert.Equal([new ProportionalCreditExcess(1, new(0m, 0m), true), new ProportionalCreditExcess(2, new(10.50m, 50m), false)], due);
    }

    [Fact]
    public void A_new_note_takes_the_pending_vat_left_by_what_the_earlier_notes_have_written()
    {
        // 42 cu 21 exigibili: nota veche a scris 21, desi acum ar iesi 0 (plata desfacuta inainte de R161), deci cei 21 neexigibili raman pentru nota noua.
        var pending = new CreditedVat(21m, 100m);
        var second = new ProportionalCreditNote(2, new(21m, 100m), null);
        Assert.Equal(new ProportionalCreditExcess(2, new(0m, 0m), true), ProportionalCreditVat.Registered(42m, pending, [New(21m, 100m) with { Exigible = new(21m, 100m) }], second, Precision));
        // Nota veche care nu a facut nimic exigibil a luat ea neexigibilul.
        Assert.Equal(new ProportionalCreditExcess(2, new(21m, 100m), false), ProportionalCreditVat.Registered(42m, pending, [New(21m, 100m) with { Exigible = new(0m, 0m) }], second, Precision));
    }

    [Fact]
    public void A_note_gives_back_only_what_the_later_notes_have_not_taken_from_the_pending_vat()
    {
        // Prima nota a ramas cu 21 exigibili dupa o plata desfacuta inainte de R161, iar a doua a luat ea cei 21 neexigibili: nu mai e nimic de intors.
        var first = New(21m, 100m) with { Exigible = new(21m, 100m) };
        var second = new ProportionalCreditNote(2, new(21m, 100m), new(0m, 0m));
        Assert.Equal([new(21m, 100m), new(0m, 0m)], All(new(21m, 100m), first, second));
        // Neexigibilul creste cu 10,50: numai atat ii revine primei note.
        Assert.Equal([new(10.50m, 50m), new(0m, 0m)], All(new(31.50m, 150m), first, second));
        // A doua nota a luat numai 10,50 din cei 21: restul se intoarce la prima.
        Assert.Equal([new(10.50m, 50m), new(0m, 0m)], All(new(21m, 100m), first, new ProportionalCreditNote(2, new(10.50m, 50m), new(0m, 0m))));
        // La fel baza neexigibila luata de o nota fara TVA.
        Assert.Equal([new(0m, 50m), new(0m, 0m)], All(new(21m, 50m), New(0m, 50m) with { Exigible = new(0m, 50m) }, new ProportionalCreditNote(2, new(0m, 50m), new(0m, 0m))));

        static IEnumerable<CreditedVat> All(CreditedVat pending, params ProportionalCreditNote[] notes) =>
            ProportionalCreditVat.Exigible(42m, pending, notes, Precision).Select(d => d.Exigible);
    }

    [Fact]
    public void After_an_undone_payment_a_note_gives_back_what_it_made_due_but_never_makes_more_due()
    {
        // Platita integral la inregistrarea notei, apoi plata desfacuta: tot TVA-ul notei incape iar in neexigibil.
        Assert.Equal(new CreditedVat(0m, 0m), Due(42m, new(42m, 200m), New(21m, 100m) with { Exigible = new(21m, 100m) }));
        // Desfacuta numai o parte: raman exigibili 10,50.
        Assert.Equal(new CreditedVat(10.50m, 50m), Due(42m, new(10.50m, 50m), New(21m, 100m) with { Exigible = new(21m, 100m) }));
        // Nota scrisa cand factura era neplatita ramane cu nimic exigibil, oricat s-a incasat dupa ea.
        Assert.Equal(new CreditedVat(0m, 0m), Due(42m, new(5m, 20m), New(21m, 100m) with { Exigible = new(0m, 0m) }));
        // Ce nu s-a schimbat ramane la leu cum s-a scris, si cand baza a fost rotunjita altfel.
        Assert.Equal(new CreditedVat(5m, 23.80m), Due(42m, new(2m, 0m), New(7m, 33.33m) with { Exigible = new(5m, 23.80m) }));
    }

    [Fact]
    public void A_note_without_vat_lowers_the_pending_base_and_only_the_rest_is_due()
    {
        Assert.Equal(new CreditedVat(0m, 0m), Due(21m, new(21m, 150m), New(0m, 50m)));
        Assert.Equal(new CreditedVat(0m, 50m), Due(21m, new(0m, 0m), New(0m, 50m)));
        Assert.Equal(new CreditedVat(0m, 6.14m), Due(21m, new(6.14m, 43.86m), New(0m, 50m)));
        Assert.Equal(new CreditedVat(0m, 0m), Due(21m, new(21m, 150m), New(0m, 50m) with { Exigible = new(0m, 50m) }));
    }

    [Fact]
    public void A_negative_invoice_keeps_the_signs_and_a_note_in_the_direction_of_the_invoice_takes_nothing()
    {
        // Factura cu TVA negativ (avansul depaseste TVA-ul liniilor, R131): nota aduce TVA cu plus, iar partea in plus anuleaza TVA-ul exigibil negativ.
        Assert.Equal(new CreditedVat(-6.30m, -20m), Due(-6.30m, new(0m, 0m), New(-6.30m, -20m)));
        Assert.Equal(new CreditedVat(0m, 0m), Due(-6.30m, new(-6.30m, -20m), New(-6.30m, -20m)));
        Assert.Equal(new CreditedVat(0m, 0m), Due(42m, new(0m, 0m), New(-21m, -100m)));
        // Factura fara TVA la incasare: tot TVA-ul notei e exigibil la data ei.
        Assert.Equal(new CreditedVat(21m, 100m), Due(0m, new(0m, 0m), New(21m, 100m)));
    }

    private static ProportionalCreditNote New(decimal vat, decimal @base) => new(1, new(vat, @base), null);

    private static CreditedVat Due(decimal invoiceVat, CreditedVat pending, ProportionalCreditNote note) =>
        Assert.Single(ProportionalCreditVat.Exigible(invoiceVat, pending, [note], Precision)).Exigible;
}
