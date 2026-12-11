using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Application.Disposals;

/// <summary>
/// Transferul in grup (02.15 M5 3.6; pasul M5.4): iesirea IMF-GRP a facturii FV-MF catre o firma a grupului creeaza in firma primitoare ciorna MFI-GRP,
/// in aceeasi tranzactie: o linie pe fisa, cu denumirea, grupa propusa (acelasi cod, altfel aceeasi clasa, altfel prima grupa activa), clasa, valoarea de
/// intrare = pretul fara TVA al facturii, seria, anul de fabricatie, garantia, articolul (daca e comun), linia sursa = linia iesirii (legatura spre fisa
/// vanzatorului), datele tehnice si atasamentele fisei. Durata propusa e cea ramasa la vanzator pe regimurile cu acelasi profil de amortizare (aceeasi
/// politica), altfel cea a grupei; primitorul o verifica si o valideaza (contrapartida 231.PRL, ca la factura de furnizor). Stornarea facturii anuleaza
/// ciorna; o intrare validata trebuie stornata intai de primitor (FA_GROUP_INTAKE_VALIDATED).
/// </summary>
public sealed class GroupTransferIntakes(IAssetDisposalStore disposals, IAssetIntakeStore intakes, IFixedAssetConfigurationStore config, IntakeLineBuilder builder,
    IEntityPropertyService properties, IAttachmentStore attachments, ICurrentContext context)
{
    /// <summary>Tipul entitatii atasamentelor fisei (core.Attachment.EntityType).</summary>
    public const string AssetAttachments = "FixedAssets.Asset";

    public async Task<long> CreateAsync(long disposalId, int targetCompanyId, string invoiceNumber, CancellationToken ct)
    {
        var source = await disposals.GroupTransferSourceAsync(context.CompanyId, disposalId, targetCompanyId, ct).ConfigureAwait(false);
        var nomenclatures = await config.ListNomenclaturesAsync(targetCompanyId, ct).ConfigureAwait(false);
        var mode = nomenclatures.Items.FirstOrDefault(i => i.Kind == NomenclatureKinds.Mode && i.IsActive && i.IntakeBehavior == IntakeOperations.IntraGroupBehavior)
            ?? throw ErpException.Conflict("FA_GROUP_TARGET_NOT_READY", "Firma primitoare nu are un mod de obținere activ pentru transferul în grup (MFI-GRP).");

        var inputs = source.Lines.Select(l => new AssetIntakeLineInput(l.Name, l.TargetGroupId, l.ClassificationId, l.IncomeAmount, 1, 0m, 0m, l.ItemId,
            l.ItemVariantId, null, null, null, null, l.SerialNumber, l.ManufactureYear, l.WarrantyUntil, null, source.SellerPartnerId,
            $"Fișa {l.InventoryNumber} (grupa {l.GroupCode}) a firmei vânzătoare")).ToList();
        var sources = source.Lines.Select(l => (IntakeLineSource?)new IntakeLineSource(FixedAssetDocumentTypes.AssetDisposal, disposalId, l.DisposalLineId)).ToList();
        var built = await builder.BuildAsync(inputs, sources, ct, targetCompanyId).ConfigureAwait(false);
        var lines = built.Select((line, index) => line with
        {
            Books = [.. line.Books.Select(b => source.Books.FirstOrDefault(s => s.DisposalLineId == source.Lines[index].DisposalLineId && s.BookCode == b.BookCode
                && s.DepreciationProfileId == b.DepreciationProfileId && s.RemainingMonths > 0) is { } seller ? b with { UsefulLifeMonths = seller.RemainingMonths } : b)],
        }).ToList();

        var record = new AssetIntakeRecord(null, targetCompanyId, source.TransactionTypeId, source.DocumentDate, source.DocumentDate, mode.Id!.Value,
            source.SellerPartnerId, invoiceNumber, null, null, false, false, $"Transfer în grup: {source.Number} din factura {invoiceNumber}.", lines, null);
        var saved = await intakes.SaveAsync(record, context.UserId, ct).ConfigureAwait(false);
        var draft = await intakes.GetAsync(targetCompanyId, saved.Id, ct).ConfigureAwait(false)
            ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Ciorna MFI-GRP nu a fost găsită în firma primitoare.");
        foreach (var line in draft.Lines)
        {
            var seller = source.Lines.First(l => l.DisposalLineId == line.SourceLineId).AssetId;
            await properties.CopyAsync(PropertyEntities.Asset, seller, targetCompanyId, line.AssetId, ct).ConfigureAwait(false);
            await attachments.CopyAsync(AssetAttachments, seller, targetCompanyId, AssetAttachments, line.AssetId, ct).ConfigureAwait(false);
        }

        return saved.Id;
    }

    /// <summary>La stornarea facturii: ciorna MFI-GRP se anuleaza; intrarea validata blocheaza stornarea pana o storneaza primitorul.</summary>
    public async Task ReverseAsync(long disposalId, CancellationToken ct)
    {
        if (await disposals.GroupTransferIntakeAsync(context.CompanyId, disposalId, ct).ConfigureAwait(false) is not { } intake || intake.Status == 3)
        {
            return;
        }

        if (intake.Status != 1)
        {
            throw ErpException.Conflict("FA_GROUP_INTAKE_VALIDATED",
                $"Intrarea {intake.Number} a firmei primitoare este validată: stornați-o întâi în firma primitoare, apoi factura.");
        }

        await intakes.CancelAsync(intake.CompanyId, context.UserId, intake.Id, intake.RowVersion, ct).ConfigureAwait(false);
    }
}
