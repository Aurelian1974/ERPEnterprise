using Erp.Core.Contracts;
using Erp.Purchasing.Contracts;
using Microsoft.Extensions.Logging;

namespace Erp.FixedAssets.Application.Intakes;

/// <summary>
/// Factura de grup legată de MFI-GRP (02.15 M5 3.6, pasul M5.8; decizia din 12.12.2026, varianta A). Firma primitoare primește bunul prin ciorna MFI-GRP creată la
/// validarea FV-MF și, separat, factura furnizorului din grup (din SPV sau încărcată manual). Ca bunul să nu intre de două ori, liniile de imobilizare ale facturii
/// al cărei furnizor e firma vânzătoare și al cărei număr (SupplierDocNo) e numărul FV-MF din MFI-GRP (SourceDocumentRef) se închid pe grupul lor de consum
/// (ASSET_IN / CIP_IN) și ies din coada „Imobilizări de preluat”. Numerele se compară fără spații, cratime și bare, fără diferență de majuscule.
/// Momentele: validarea facturii (înaintea generării automate MFI-FF) și validarea MFI-GRP (factura venită înaintea ei); anularea sau stornarea MFI-GRP de către
/// primitor redeschide liniile, dacă nu mai e altă MFI-GRP cu același număr. Anularea ciornei de către vânzător (stornarea FV-MF) nu le redeschide: factura
/// primitorului se stornează și ea (nota de credit), iar liniile ei ies din coadă odată cu ea.
/// Închiderile pe ASSET_IN / CIP_IN le face numai acest pas. Achizițiile întreabă aici dacă linia e acoperită de MFI-GRP (IGroupAssetIntakeReader, R214).
/// </summary>
public sealed class GroupInvoiceMatching(IAssetPurchaseLineReader purchases, IAssetIntakeStore intakes, IDocumentLinkService links, ICurrentContext context,
    ILogger<GroupInvoiceMatching> log) : IGroupAssetIntakeReader
{
    /// <summary>Liniile date care au o intrare MFI-GRP în ciornă sau validată (același partener, numărul furnizorului = numărul FV-MF), cu intrarea lor.</summary>
    public async Task<IReadOnlyList<(AssetPurchaseLineDto Line, GroupIntakeRef Intake)>> MatchAsync(IEnumerable<AssetPurchaseLineDto> lines, CancellationToken ct)
    {
        var matched = new List<(AssetPurchaseLineDto, GroupIntakeRef)>();
        foreach (var partner in lines.Where(l => Normalize(l.SupplierDocNo).Length > 0).GroupBy(l => l.PartnerId))
        {
            var groupIntakes = await intakes.ListGroupIntakesAsync(context.CompanyId, partner.Key, ct).ConfigureAwait(false);
            foreach (var line in partner)
            {
                var number = Normalize(line.SupplierDocNo);
                if (groupIntakes.FirstOrDefault(i => Normalize(i.SourceDocumentRef) == number) is { } intake)
                {
                    matched.Add((line, intake));
                }
            }
        }

        return matched;
    }

    public async Task<IReadOnlyDictionary<long, string>> ListAsync(int companyId, IReadOnlyCollection<long> invoiceLineIds, CancellationToken ct) =>
        (await MatchAsync(await purchases.ListAsync(companyId, invoiceLineIds, ct).ConfigureAwait(false), ct).ConfigureAwait(false))
            .ToDictionary(m => m.Line.LineId, m => Label(m.Intake.Number));

    /// <summary>La validarea facturii de furnizor: o leagă de MFI-GRP cu același partener și număr, dacă există.</summary>
    public async Task OnInvoiceValidatedAsync(long invoiceId, CancellationToken ct)
    {
        var lines = (await purchases.ListAsync(context.CompanyId, null, ct).ConfigureAwait(false)).Where(l => l.InvoiceId == invoiceId).ToList();
        if (lines.Count == 0 || Normalize(lines[0].SupplierDocNo) is not { Length: > 0 } number)
        {
            return;
        }

        var intake = (await intakes.ListGroupIntakesAsync(context.CompanyId, lines[0].PartnerId, ct).ConfigureAwait(false))
            .FirstOrDefault(i => Normalize(i.SourceDocumentRef) == number);
        if (intake is not null)
        {
            await CloseAsync(lines, Label(intake.Number), ct).ConfigureAwait(false);
        }
    }

    /// <summary>La validarea MFI-GRP: facturile furnizorului din grup cu numărul FV-MF, venite înaintea ei.</summary>
    public async Task OnGroupIntakeValidatedAsync(AssetIntakeData intake, string number, CancellationToken ct)
    {
        if (await MatchingLinesAsync(intake, ct).ConfigureAwait(false) is { Count: > 0 } lines)
        {
            await CloseAsync(lines, Label(number), ct).ConfigureAwait(false);
        }
    }

    /// <summary>La anularea sau stornarea MFI-GRP de către primitor: liniile facturii redevin „de preluat”, dacă nu le acoperă altă MFI-GRP.</summary>
    public async Task OnGroupIntakeRemovedAsync(AssetIntakeData intake, CancellationToken ct)
    {
        if (await MatchingLinesAsync(intake, ct).ConfigureAwait(false) is not { Count: > 0 } lines)
        {
            return;
        }

        var number = Normalize(intake.SourceDocumentRef);
        var others = await intakes.ListGroupIntakesAsync(context.CompanyId, intake.PartnerId!.Value, ct).ConfigureAwait(false);
        if (others.Any(i => i.Id != intake.Id && Normalize(i.SourceDocumentRef) == number))
        {
            return;
        }

        foreach (var line in lines)
        {
            await links.ReopenLineAsync(PendingLines.Key(line), ct).ConfigureAwait(false);
        }
    }

    /// <summary>Numărul fără spații, cratime, bare și puncte, cu majuscule; gol dacă lipsește.</summary>
    public static string Normalize(string? number) =>
        number is null ? string.Empty : new string([.. number.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant)]);

    private async Task<List<AssetPurchaseLineDto>> MatchingLinesAsync(AssetIntakeData intake, CancellationToken ct)
    {
        if (intake.Behavior != IntakeOperations.IntraGroupBehavior || intake.PartnerId is not { } partnerId
            || Normalize(intake.SourceDocumentRef) is not { Length: > 0 } number)
        {
            return [];
        }

        return [.. (await purchases.ListAsync(context.CompanyId, null, ct).ConfigureAwait(false))
            .Where(l => l.PartnerId == partnerId && Normalize(l.SupplierDocNo) == number)];
    }

    private async Task CloseAsync(IReadOnlyList<AssetPurchaseLineDto> lines, string label, CancellationToken ct)
    {
        var available = await links.GetAvailableAsync([.. lines.Select(PendingLines.Key)], ct).ConfigureAwait(false);
        foreach (var line in lines)
        {
            var state = available.FirstOrDefault(a => a.Line.DocumentType == line.DocumentType && a.Line.LineId == line.LineId);
            if (state is null)
            {
                continue;
            }

            if (state.Available > 0m)
            {
                await links.CloseLineAsync(PendingLines.Key(line), state.Available, $"Preluată prin transferul în grup {label}", ct).ConfigureAwait(false);
            }

            if (state.InDraft + state.Consumed > 0m)
            {
                // O parte a liniei era deja luată într-o intrare (de exemplu MFI-FF generată din coadă înaintea legării): rămâne de verificat de utilizator.
                log.LogWarning("Factura de grup {Number}, linia {LineNumber}: {Taken} din {Qty} erau deja preluate înaintea legării de {Label}.", line.Number,
                    line.LineNumber, state.InDraft + state.Consumed, line.QtyBase, label);
            }
        }
    }

    private static string Label(string? number) => number ?? "(ciornă)";
}
