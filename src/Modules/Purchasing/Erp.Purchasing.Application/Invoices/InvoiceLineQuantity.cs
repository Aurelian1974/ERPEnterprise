using Erp.Core.Contracts;

namespace Erp.Purchasing.Application.Invoices;

/// <summary>
/// Cantitatea și valoarea unei linii, când se știu dinainte (R219). Documentul ține cantitatea în unitatea de măsură a liniei cu 6 zecimale: 100 de bucăți la cutia de 12
/// sunt 8,333333 cutii, iar 8,333333 × 12 = 99,999996, nu 100. De aceea cantitatea primită se compară în unitatea de măsură a liniei, iar cantitatea de bază și valoarea
/// deja știute se iau întocmai, nu se socotesc din nou din cele 6 zecimale.
/// </summary>
public static class InvoiceLineQuantity
{
    /// <summary>
    /// Linia luată din sursă, cu cantitatea ei de bază (cu minus la notă). Valoarea se înmulțește înainte de împărțirea la factor: 4 bucăți din cutia de 12, la 120.000 lei
    /// cutia, sunt 40.000,00 și la firma care rotunjește spre zero, nu 39.999,99.
    /// </summary>
    public static InvoiceLineDraft Taken(InvoiceLineDraft draft, decimal qtyBase, PrecisionInfo precision) => draft with
    {
        Qty = qtyBase / draft.UomFactor, KnownQtyBase = PrecisionRounding.Quantity(qtyBase, precision),
        KnownNetAmount = PrecisionRounding.Amount(qtyBase * draft.UnitPrice * (1m - (draft.DiscountPct / 100m)) / draft.UomFactor, precision),
    };

    /// <summary>
    /// Linia salvată din nou: cu aceeași cantitate își păstrează cantitatea de bază, iar dacă și prețul, și reducerea sunt aceleași, și valoarea. La cantitate schimbată
    /// totul se socotește din ce s-a scris; la preț schimbat, numai valoarea.
    /// </summary>
    public static InvoiceLineDraft Saved(InvoiceLineDraft draft, SupplierInvoiceLineDto line) => PrecisionRounding.Stored(draft.Qty) != line.Qty ? draft
        : draft with { KnownQtyBase = line.QtyBase, KnownNetAmount = SamePrice(draft, line) ? line.NetAmount : null };

    /// <summary>
    /// Linia modificată a notei. Cantitatea de bază e cea salvată, dacă nu s-a schimbat cantitatea; altfel cât se mai poate credita din linia sursă, dacă se scrie la fel în
    /// unitatea de măsură a liniei, sau cea scrisă, la zecimalele firmei. Valoarea se socotește din cantitatea de bază numai când aceasta arată chiar cantitatea liniei; altfel
    /// din cantitatea scrisă: 1,5 grame rămân 1,5 și când firma ține kilogramele cu 3 zecimale (0,002). Așa valoarea depinde numai de cantitate și de preț, nu de câmpul schimbat.
    /// </summary>
    public static InvoiceLineDraft Credited(InvoiceLineDraft draft, decimal creditable, SupplierInvoiceLineDto? invoiceLine, PrecisionInfo precision)
    {
        if (invoiceLine is not null && IsWhole(draft, invoiceLine) && (draft.KnownQtyBase ?? -creditable) == -invoiceLine.QtyBase)
        {
            return WholeInvoiceLine(draft, invoiceLine, precision);
        }

        var written = PrecisionRounding.Quantity(Math.Abs(draft.Qty) * draft.UomFactor, precision);
        return Exact(draft, draft.KnownQtyBase ?? -(Shows(draft, creditable) ? creditable : written), precision);
    }

    /// <summary>Nota pe toată linia facturii e linia ei, cu minus: cantitatea, cantitatea de bază și, la prețul ei, valoarea.</summary>
    public static InvoiceLineDraft WholeInvoiceLine(InvoiceLineDraft draft, SupplierInvoiceLineDto invoiceLine, PrecisionInfo precision)
    {
        var line = draft with { Qty = -invoiceLine.Qty, KnownQtyBase = -invoiceLine.QtyBase, KnownNetAmount = null };
        return SamePrice(draft, invoiceLine) ? line with { KnownNetAmount = -invoiceLine.NetAmount } : Exact(line, -invoiceLine.QtyBase, precision);
    }

    /// <summary>Cantitatea notei e toată linia facturii, în unitatea ei de măsură: 8,3333 cutii nu sunt cele 8,333333, chiar dacă la 3 zecimale dau tot 100 de bucăți.</summary>
    public static bool IsWhole(InvoiceLineDraft draft, SupplierInvoiceLineDto invoiceLine) =>
        PrecisionRounding.Stored(Math.Abs(draft.Qty)) == invoiceLine.Qty || Shows(draft, invoiceLine.QtyBase);

    /// <summary>Cantitatea de bază (pozitivă) se scrie, în unitatea de măsură a liniei, ca a ei.</summary>
    private static bool Shows(InvoiceLineDraft draft, decimal qtyBase) =>
        qtyBase > 0m && PrecisionRounding.Stored(qtyBase / draft.UomFactor) == PrecisionRounding.Stored(Math.Abs(draft.Qty));

    private static InvoiceLineDraft Exact(InvoiceLineDraft draft, decimal qtyBase, PrecisionInfo precision) =>
        Shows(draft, -qtyBase) ? Taken(draft, qtyBase, precision) with { KnownQtyBase = qtyBase } : draft;

    private static bool SamePrice(InvoiceLineDraft draft, SupplierInvoiceLineDto line) =>
        PrecisionRounding.Stored(draft.UnitPrice) == line.UnitPrice && draft.DiscountPct == line.DiscountPct;
}
