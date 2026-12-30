using Erp.Core.Contracts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Invoices;

/// <summary>O linie de factură, pentru întrebarea dacă a intrat în registrul de imobilizări; Label o numește în mesajul refuzului.</summary>
public sealed record AssetLineRef(long InvoiceId, long LineId, byte NonStockAssetKind, string Label);

/// <summary>
/// Linia de imobilizare preluată în registru (02.15 M2: fișă, modernizare sau cost al investiției în curs), și numai în ciornă, nu se mai schimbă din Achiziții: factura ei
/// nu se stornează, linia nu trece pe cheltuială și nu primește notă de credit până când intrarea nu e stornată sau anulată (50046; R214). Achizițiile citesc legăturile
/// Nucleului pe grupurile registrului, fără dependență de Mijloace fixe. Bunul intrat prin transferul în grup (MFI-GRP, M5.8) nu are legătură pe linie: îl spune
/// IGroupAssetIntakeReader și oprește nota de credit și trecerea pe cheltuială, nu și stornările.
/// </summary>
public sealed class AssetLineRegister(IDocumentLinkService links, IEnumerable<IGroupAssetIntakeReader> groupIntakes, ICurrentContext context)
{
    /// <summary>În tranzacția comenzii: blochează facturile, ca o preluare simultană să aștepte, apoi verifică liniile de imobilizare date.</summary>
    public async Task EnsureNotTakenAsync(IEnumerable<AssetLineRef> lines, string action, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var assets = lines.Where(l => l.NonStockAssetKind > 0).DistinctBy(l => l.LineId).ToList();
        if (assets.Count == 0)
        {
            return;
        }

        await links.LockSourcesAsync(assets.Select(l => (PurchaseDocumentTypes.SupplierInvoice, l.InvoiceId)), ct).ConfigureAwait(false);
        var available = await links.GetAvailableAsync([.. assets.Select(Key)], ct).ConfigureAwait(false);
        if (assets.FirstOrDefault(l => available.Any(a => a.Line.LineId == l.LineId && a.InDraft + a.Consumed > 0m)) is { } taken)
        {
            throw ErpException.Conflict(DocumentLinkErrorCodes.SourceLineLocked,
                $"{taken.Label} este preluată în registrul de imobilizări; stornați întâi intrarea ei (sau anulați-o, dacă e ciornă), apoi {action}.");
        }
    }

    /// <summary>
    /// Pentru documentele care scad valoarea liniei (nota de credit, „nu e imobilizare”): ca <see cref="EnsureNotTakenAsync"/>, plus bunul intrat prin transferul în grup.
    /// Valoarea lui de pe 231 a trecut deja pe fișă, deci intrarea MFI-GRP se stornează (sau ciorna ei se anulează) întâi.
    /// </summary>
    public async Task EnsureFreeAsync(IEnumerable<AssetLineRef> lines, string action, CancellationToken ct)
    {
        var assets = lines.Where(l => l.NonStockAssetKind > 0).DistinctBy(l => l.LineId).ToList();
        await EnsureNotTakenAsync(assets, action, ct).ConfigureAwait(false);
        if (assets.Count == 0)
        {
            return;
        }

        foreach (var reader in groupIntakes)
        {
            var covered = await reader.ListAsync(context.CompanyId, [.. assets.Select(l => l.LineId)], ct).ConfigureAwait(false);
            if (assets.FirstOrDefault(l => covered.ContainsKey(l.LineId)) is { } taken)
            {
                throw ErpException.Conflict(DocumentLinkErrorCodes.SourceLineLocked,
                    $"{taken.Label} a intrat în registrul de imobilizări prin transferul în grup {covered[taken.LineId]}; stornați întâi intrarea lui (sau anulați-o, dacă e "
                    + $"ciornă), apoi {action}.");
            }
        }
    }

    private static SourceLineKey Key(AssetLineRef line) => new(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.SupplierInvoice, line.InvoiceId, line.LineId,
        line.NonStockAssetKind == 2 ? PurchaseConsumptionGroups.CipIn : PurchaseConsumptionGroups.AssetIn);
}
