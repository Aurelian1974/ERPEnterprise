using Erp.Core.Contracts;

namespace Erp.Finance.Domain.Settlement;

/// <summary>TVA-ul trecut pe 4428 si baza lui, in sensul in care le scade nota de credit (pozitive la nota obisnuita).</summary>
public sealed record CreditedVat(decimal Vat, decimal Base)
{
    public static CreditedVat Zero { get; } = new(0m, 0m);

    public CreditedVat Plus(CreditedVat other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return new(Vat + other.Vat, Base + other.Base);
    }

    public CreditedVat Minus(CreditedVat other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return new(Vat - other.Vat, Base - other.Base);
    }
}

/// <summary>O nota de credit fara randuri pe cote: ce scade din factura si ce a facut deja exigibil (null la nota care se inregistreaza acum).</summary>
public sealed record ProportionalCreditNote(long OpenItemId, CreditedVat Credited, CreditedVat? Exigible)
{
    /// <summary>Cat a luat nota deja din neexigibilul facturii: ce nu a facut exigibil din ea; nimic, la nota care se inregistreaza acum.</summary>
    public CreditedVat Taken => Exigible is null ? CreditedVat.Zero : Credited.Minus(Exigible);
}

/// <summary>
/// Cat trebuie sa fie exigibil din nota (se scrie cu semn opus). TakesLastPending: nota ia exact tot neexigibilul ramas, deci nimic nu devine exigibil, dar nici
/// nu mai e nimic de amanat (R209).
/// </summary>
public sealed record ProportionalCreditExcess(long OpenItemId, CreditedVat Exigible, bool TakesLastPending);

/// <summary>
/// Notele de credit ale unei facturi cu TVA la incasare fara randuri pe cote (de dinainte de R207; F3 3.7, R130), ca functie pura: nota scade intai neexigibilul
/// ramas al facturii (TVA-ul ei minus ce a facut exigibil si minus notele de dinainte); ce il depaseste devine exigibil cu semn opus. La fel se socoteste din nou
/// dupa desfacerea unei plati (R161): neexigibilul a crescut, deci din ce facuse nota exigibil se intoarce o parte sau tot. Neexigibilul luat deja de o nota ramane
/// al ei, si fata de notele de dinaintea ei: altfel acelasi neexigibil s-ar scadea de doua ori.
/// </summary>
public static class ProportionalCreditVat
{
    /// <summary>
    /// Nota care se inregistreaza acum, dupa cele deja inregistrate ale facturii: ele scad neexigibilul cu ce au scris si nu se socotesc din nou, fiindca aici nu li
    /// s-ar scrie diferenta. O plata desfacuta inainte de R161 a putut lasa scris mai mult decat ar iesi acum.
    /// </summary>
    public static ProportionalCreditExcess Registered(decimal invoiceVat, CreditedVat pending, IEnumerable<ProportionalCreditNote> earlier, ProportionalCreditNote note,
        PrecisionInfo precision)
    {
        ArgumentNullException.ThrowIfNull(earlier);
        return Exigible(invoiceVat, earlier.Aggregate(pending, (left, n) => left.Minus(n.Taken)), [note], precision)[0];
    }

    /// <summary>
    /// <paramref name="invoiceVat"/>: TVA-ul facturii pe 4428, in sensul documentului; <paramref name="pending"/>: ce nu a devenit exigibil din ea, inaintea
    /// notelor date, care vin in ordinea inregistrarii.
    /// </summary>
    public static IReadOnlyList<ProportionalCreditExcess> Exigible(decimal invoiceVat, CreditedVat pending, IEnumerable<ProportionalCreditNote> notes, PrecisionInfo precision)
    {
        ArgumentNullException.ThrowIfNull(pending);
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(precision);
        var ordered = notes.ToList();
        var free = ordered.Aggregate(pending, (left, n) => left.Minus(n.Taken));
        var result = new List<ProportionalCreditExcess>();
        foreach (var note in ordered)
        {
            // Nota pune la loc ce luase ea si ia din nou: din ce e liber, in ordinea inregistrarii.
            var available = free.Plus(note.Taken);
            var due = Due(invoiceVat, available, note, precision);
            result.Add(new ProportionalCreditExcess(note.OpenItemId, due, note.Credited.Vat != 0m && available.Vat == note.Credited.Vat));
            free = available.Minus(note.Credited.Minus(due));
        }

        return result;
    }

    private static CreditedVat Due(decimal invoiceVat, CreditedVat pending, ProportionalCreditNote note, PrecisionInfo precision)
    {
        var (vat, @base) = note.Credited;
        if (vat == 0m)
        {
            // Nota fara TVA (scutit) scade baza neexigibila ramasa (R207).
            return new CreditedVat(0m, NotOver(note.Exigible?.Base, Over(@base, pending.Base)));
        }

        // Nota cu TVA-ul in sensul facturii nu scade nimic: il adauga la neexigibil.
        var due = NotOver(note.Exigible?.Vat, Math.Sign(vat) == -Math.Sign(invoiceVat) ? 0m : Over(vat, pending.Vat));
        return note.Exigible is { } written && written.Vat == due ? written
            : new CreditedVat(due, due == vat ? @base : PrecisionRounding.Amount(@base * due / vat, precision));
    }

    /// <summary>Partea din suma notei care depaseste ce a ramas, in sensul notei.</summary>
    private static decimal Over(decimal amount, decimal pending)
    {
        var sign = Math.Sign(amount);
        return amount - (sign * Math.Clamp(sign * pending, 0m, Math.Abs(amount)));
    }

    /// <summary>Nota deja inregistrata nu face mai mult exigibil decat a facut: ce urmeaza dupa ea se ia la inchiderea facturii.</summary>
    private static decimal NotOver(decimal? written, decimal due) => written is not { } was || Math.Abs(due) <= Math.Abs(was) ? due : was;
}
