using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Disposals;

namespace Erp.FixedAssets.Application.Intakes;

// Optiunea de pe ciorna MFI-GRP (02.15 M5 3.6; plan 5.1, 13.12.2026): primitorul alege, pe document, durata ramasa la vanzator (propusa la creare pe regimurile
// cu acelasi profil) sau durata intreaga propusa de grupa lui. Interogarea da ambele valori pe linie si regim; ecranul le pune in formular, iar salvarea
// ramane cea a ciornei generate (SaveAssetIntakeDetails).

/// <summary>Durata unui regim al liniei: a grupei primitorului si, daca vanzatorul are regimul cu acelasi profil si luni ramase, cea ramasa la el.</summary>
public sealed record GroupTransferLifeDto(short LineNumber, string BookCode, int DepreciationProfileId, short GroupMonths, short? SellerRemainingMonths);

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.IntakeCreate)]
public sealed record GetGroupTransferLives(long Id) : IQuery<IReadOnlyList<GroupTransferLifeDto>>;

internal sealed class GetGroupTransferLivesHandler(IAssetIntakeStore intakes, IAssetDisposalStore disposals, IntakeLineBuilder lineBuilder, ICurrentContext context)
    : IQueryHandler<GetGroupTransferLives, IReadOnlyList<GroupTransferLifeDto>>
{
    public async Task<IReadOnlyList<GroupTransferLifeDto>> Handle(GetGroupTransferLives request, CancellationToken cancellationToken)
    {
        var intake = await intakes.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw IntakeRules.NotFound();
        if (intake.Behavior != IntakeOperations.IntraGroupBehavior)
        {
            throw IntakeRules.Invalid(IntakeErrorCodes.TransactionNotSupported, $"Intrarea {intake.TransactionCode} nu este din transfer în grup (MFI-GRP).");
        }

        var current = intake.Lines.OrderBy(l => l.LineNumber).ToList();
        var inputs = current.Select(l => new AssetIntakeLineInput(l.Name, l.AssetGroupId, l.ClassificationId, l.IntakeValue, 1, l.NonDeductibleVat, l.AdditionalCost,
            l.ItemId, l.ItemVariantId, l.LocationId, l.ResponsibleEmployeeId, l.CostCenterId, l.DepartmentId, l.SerialNumber, l.ManufactureYear, l.WarrantyUntil,
            l.ParentLineNumber, l.SupplierPartnerId, null, null)).ToList();
        var proposed = await lineBuilder.BuildAsync(inputs, null, cancellationToken).ConfigureAwait(false);
        var seller = await disposals.GroupTransferRemainingAsync(context.CompanyId, intake.Id, cancellationToken).ConfigureAwait(false);

        return [.. current.SelectMany((line, index) => proposed[index].Books.Select(b => new GroupTransferLifeDto(line.LineNumber, b.BookCode,
            b.DepreciationProfileId, b.UsefulLifeMonths,
            seller.FirstOrDefault(s => s.LineNumber == line.LineNumber && s.BookCode == b.BookCode && s.DepreciationProfileId == b.DepreciationProfileId
                && s.RemainingMonths > 0)?.RemainingMonths)))];
    }
}
