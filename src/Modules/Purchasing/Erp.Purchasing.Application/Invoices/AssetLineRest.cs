using Erp.Core.Contracts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Invoices;

/// <summary>
/// Restul de rotunjire al liniei de imobilizare (A5 4.11, R214). Fiecare notă de credit își rotunjește valoarea, partea nedeductibilă a TVA-ului și leii: trei note de câte o
/// bucată, la 33,33, nu fac 100,00. Nota care ia ultimele bucăți ale liniei (sau, la reducerea de preț, toată valoarea rămasă) scoate de pe 231 exact ce a mai rămas din
/// linie; suma ei rămâne cea din documentul furnizorului, iar restul trece pe cheltuială, ca valoarea rămasă fără bucăți.
/// </summary>
public sealed class AssetLineRest(IAssetPurchaseLineReader assets, ICurrentContext context)
{
    /// <summary>
    /// Pentru nota <paramref name="note"/>, încă nevalidată, cu sursele blocate: corecția de pus pe linia ei, în lei. <paramref name="exhausted"/> = liniile de factură
    /// cărora reducerea de preț le ia toată valoarea fără TVA; null la nota pe cantitate, unde linia se închide odată cu ultima bucată. Reducerea care ar lăsa pe linie o
    /// valoare cu minus, din rotunjiri, o închide și ea la zero.
    /// </summary>
    public async Task<IReadOnlyList<(long LineId, decimal AmountRon)>> FindAsync(SupplierInvoiceDetail note, IReadOnlySet<long>? exhausted, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(note);
        var lines = note.Lines.Where(IsAsset).Select(l => l.SourceLineId!.Value).Distinct().ToList();
        return lines.Count == 0 ? [] : Of(note.Lines, await assets.ListAsync(context.CompanyId, lines, ct).ConfigureAwait(false), exhausted);
    }

    /// <summary>Ca mai sus, din liniile notei și din ce a mai rămas din liniile de factură înaintea ei.</summary>
    public static IReadOnlyList<(long LineId, decimal AmountRon)> Of(IReadOnlyList<SupplierInvoiceLineDto> noteLines, IReadOnlyList<AssetPurchaseLineDto> remaining,
        IReadOnlySet<long>? exhausted)
    {
        ArgumentNullException.ThrowIfNull(noteLines);
        ArgumentNullException.ThrowIfNull(remaining);
        var result = new List<(long, decimal)>();
        foreach (var group in noteLines.Where(IsAsset).GroupBy(l => l.SourceLineId!.Value))
        {
            var left = remaining.FirstOrDefault(r => r.LineId == group.Key);
            if (left is null)
            {
                continue;
            }

            var rest = left.ValueRon + group.Sum(l => SupplierInvoiceRules.CapitalizedValue(l).AmountRon);
            var closes = exhausted is null ? left.QtyBase + group.Sum(l => l.QtyBase) == 0m : rest < 0m || exhausted.Contains(group.Key);
            if (closes && rest != 0m)
            {
                result.Add((group.Last().Id, -rest));
            }
        }

        return result;
    }

    private static bool IsAsset(SupplierInvoiceLineDto line) =>
        line is { NonStockAssetKind: > 0, SourceDocumentType: PurchaseDocumentTypes.SupplierInvoice, SourceLineId: not null };
}
