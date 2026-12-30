using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Settlement;
using Erp.Sales.Application.Invoices;

namespace Erp.Sales.Application.Credits;

/// <summary>
/// Impartirea notei de credit pe facturile ei (V6 5.1, F3 4.1; R160), dupa factura initiala a liniilor: Finantele fac din fiecare parte o partida alocata pe
/// factura ei, iar TVA-ul la incasare se scade din al aceleiasi facturi.
/// </summary>
public static class CreditNoteParts
{
    /// <summary>
    /// Partile notei, in ordinea liniilor; null daca nota nu are cel putin doua. TVA-ul unei parti e al liniilor ei, pe codul cotei; diferenta de rotunjire
    /// fata de TVA-ul notei (calculat pe baza ei intreaga) ramane pe ultima parte cu cota, iar cea fata de total, pe ultima parte.
    /// </summary>
    public static IReadOnlyList<CreditNotePart>? Build(SalesInvoiceDetail note, AccountingPayload accounting, IReadOnlyDictionary<int, string> rateCodes)
    {
        ArgumentNullException.ThrowIfNull(note);
        ArgumentNullException.ThrowIfNull(accounting);
        ArgumentNullException.ThrowIfNull(rateCodes);
        var h = note.Header;
        var groups = note.Lines.GroupBy(l => l.OriginalInvoiceId).Select(g => (InvoiceId: g.Key, Lines: g.ToList())).ToList();
        if (!h.IsReversal || h.ReversedInvoiceId is not null || groups.Count < 2)
        {
            return null;
        }

        var lineIds = groups.Select(g => g.Lines.Select(l => l.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToHashSet(StringComparer.Ordinal)).ToList();
        var components = lineIds.Select(ids => accounting.Components.Where(c => c.SourceLineRef is { } line && ids.Contains(line)).ToList()).ToList();
        var vat = new decimal[groups.Count];
        var vatRon = new decimal[groups.Count];
        foreach (var total in accounting.Components.Where(c => c.Component == "Vat"))
        {
            bool OfRate(SalesInvoiceLineDto l) =>
                rateCodes.GetValueOrDefault(l.VatRateId) == total.VatRateCode && l.VatPercent == total.VatRatePercent && l.VatCategoryCode == total.VatCategory;
            var members = Enumerable.Range(0, groups.Count).Where(i => groups[i].Lines.Any(OfRate)).ToList();
            var (left, leftRon) = (total.Amount, total.AmountRon);
            foreach (var i in members)
            {
                var own = groups[i].Lines.Where(OfRate).ToList();
                var (amount, amountRon) = i == members[^1] ? (left, leftRon) : (own.Sum(l => l.VatAmount), own.Sum(l => l.VatAmountRon));
                (left, leftRon) = (left - amount, leftRon - amountRon);
                (vat[i], vatRon[i]) = (vat[i] + amount, vatRon[i] + amountRon);
                if (amount != 0m || amountRon != 0m)
                {
                    components[i].Add(total with { Amount = amount, AmountRon = amountRon });
                }
            }
        }

        var totals = groups.Select((g, i) => (Amount: g.Lines.Sum(l => l.NetAmount) + vat[i], Ron: g.Lines.Sum(l => l.NetAmountRon) + vatRon[i])).ToList();
        totals[^1] = (h.TotalAmount - totals.SkipLast(1).Sum(t => t.Amount), h.TotalAmountRon - totals.SkipLast(1).Sum(t => t.Ron));
        return [.. groups.Select((g, i) => new CreditNotePart(g.InvoiceId, totals[i].Amount, totals[i].Ron, vat[i], vatRon[i]) { Components = components[i] })];
    }
}
