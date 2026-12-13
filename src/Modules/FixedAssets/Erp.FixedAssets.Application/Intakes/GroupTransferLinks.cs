using Erp.Core.Contracts;
using Erp.FixedAssets.Contracts;
using Erp.Purchasing.Contracts;

namespace Erp.FixedAssets.Application.Intakes;

// Legaturile transferului in grup in ecrane (02.15 M5 3.6; pasii M5.4, M5.8; plan 5.1, E13): intrarea MFI-GRP arata fisa vanzatorului, iar coada
// „Imobilizari de preluat” si factura de furnizor arata MFI-GRP de care s-a legat factura, cu partea unei linii deja preluate inaintea legarii.

/// <summary>Originea unei linii MFI-GRP: firma vanzatoare, iesirea IMF-GRP si fisa vanzatorului (numai citire; fisa e in alta firma).</summary>
public sealed record GroupTransferOriginDto(long IntakeLineId, string SellerCompanyName, string? DisposalNumber, string InventoryNumber, string AssetName);

/// <summary>
/// O linie de imobilizare a unei facturi de furnizor legata de o intrare MFI-GRP (acelasi partener, numarul furnizorului = numarul FV-MF). ClosedQty = bucatile
/// inchise de legare; TakenBeforeQty = bucatile deja luate intr-o intrare (ciorna sau validata) inaintea legarii, de verificat de utilizator.
/// </summary>
public sealed record GroupInvoiceMatchDto(long InvoiceId, string InvoiceNumber, string? SupplierDocNo, string PartnerName, long LineId, short LineNumber,
    string VariantName, string Qty, long IntakeId, string? IntakeNumber, byte IntakeStatus, string ClosedQty, string TakenBeforeQty);

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record GetGroupTransferOrigin(long IntakeId) : IQuery<IReadOnlyList<GroupTransferOriginDto>>;

/// <summary>Facturile de grup legate de MFI-GRP; InvoiceId dat = numai liniile acelei facturi (ecranul facturii din Achizitii).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record GetGroupInvoiceMatches(long? InvoiceId = null) : IQuery<IReadOnlyList<GroupInvoiceMatchDto>>;

internal sealed class GroupTransferLinkHandlers(IAssetIntakeStore intakes, IAssetPurchaseLineReader purchases, IDocumentLinkService links,
    ICurrentContext context)
    : IQueryHandler<GetGroupTransferOrigin, IReadOnlyList<GroupTransferOriginDto>>, IQueryHandler<GetGroupInvoiceMatches, IReadOnlyList<GroupInvoiceMatchDto>>
{
    public Task<IReadOnlyList<GroupTransferOriginDto>> Handle(GetGroupTransferOrigin request, CancellationToken cancellationToken) =>
        intakes.GroupTransferOriginAsync(context.CompanyId, request.IntakeId, cancellationToken);

    public async Task<IReadOnlyList<GroupInvoiceMatchDto>> Handle(GetGroupInvoiceMatches request, CancellationToken cancellationToken)
    {
        var lines = (await purchases.ListAsync(context.CompanyId, null, cancellationToken).ConfigureAwait(false))
            .Where(l => (request.InvoiceId is null || l.InvoiceId == request.InvoiceId) && l.DocumentType == PurchaseDocumentTypes.SupplierInvoice
                && GroupInvoiceMatching.Normalize(l.SupplierDocNo).Length > 0)
            .ToList();
        if (lines.Count == 0)
        {
            return [];
        }

        var matched = new List<(AssetPurchaseLineDto Line, GroupIntakeRef Intake)>();
        foreach (var partner in lines.GroupBy(l => l.PartnerId))
        {
            var groupIntakes = await intakes.ListGroupIntakesAsync(context.CompanyId, partner.Key, cancellationToken).ConfigureAwait(false);
            foreach (var line in partner)
            {
                var number = GroupInvoiceMatching.Normalize(line.SupplierDocNo);
                if (groupIntakes.FirstOrDefault(i => GroupInvoiceMatching.Normalize(i.SourceDocumentRef) == number) is { } intake)
                {
                    matched.Add((line, intake));
                }
            }
        }

        if (matched.Count == 0)
        {
            return [];
        }

        var available = await links.GetAvailableAsync([.. matched.Select(m => PendingLines.Key(m.Line))], cancellationToken).ConfigureAwait(false);
        return [.. matched.OrderBy(m => m.Line.DocumentDate).ThenBy(m => m.Line.InvoiceId).ThenBy(m => m.Line.LineNumber).Select(m =>
        {
            var state = available.FirstOrDefault(a => a.Line.DocumentType == m.Line.DocumentType && a.Line.LineId == m.Line.LineId);
            return new GroupInvoiceMatchDto(m.Line.InvoiceId, m.Line.Number, m.Line.SupplierDocNo, m.Line.PartnerName, m.Line.LineId, m.Line.LineNumber,
                m.Line.VariantName, FaAmounts.Qty(m.Line.QtyBase), m.Intake.Id, m.Intake.Number, m.Intake.Status, FaAmounts.Qty(state?.Closed ?? 0m),
                FaAmounts.Qty((state?.InDraft ?? 0m) + (state?.Consumed ?? 0m)));
        })];
    }
}
