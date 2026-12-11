using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Operations;
using Erp.Inventory.Contracts;

namespace Erp.FixedAssets.Application.Disposals;

/// <summary>
/// Procesul-verbal de scoatere din functiune a mijloacelor fixe (cod 14-2-3/aA, anexa 2 la OMFP 2634/2015; 02.15 M5 3.3, pasul M5.2), tiparit din casare:
/// constatarile comisiei, fisele cu valoarea si amortizarea pana la scoatere, materialele rezultate cu intrarea NIR-REC si comisia. Valorile numai cu dreptul de valori.
/// </summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record PrintAssetDisposal(long Id) : IQuery<ExportedFile>;

internal sealed class PrintAssetDisposalHandler(IAssetDisposalStore store, IOperationFormPrinter printer, ICompanyDirectory companies,
    IEnumerable<IWarehouseLookup> warehouses, ICurrentContext context) : IQueryHandler<PrintAssetDisposal, ExportedFile>
{
    public async Task<ExportedFile> Handle(PrintAssetDisposal request, CancellationToken cancellationToken)
    {
        var disposal = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Ieșirea nu există în firma curentă.");
        string? warehouse = null;
        if (disposal.RecoveryWarehouseId is { } id && warehouses.FirstOrDefault() is { } lookup
            && await lookup.GetAsync(id, cancellationToken).ConfigureAwait(false) is { } w)
        {
            warehouse = $"{w.Code} · {w.Name}";
        }

        var company = await companies.GetAtAsync(context.CompanyId, disposal.DocumentDate, cancellationToken).ConfigureAwait(false);
        var name = disposal.Number is null ? $"ciorna-{disposal.Id}" : string.Concat(disposal.Number.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '-'));
        return new ExportedFile($"pv-scoatere-din-functiune-{name}.pdf", "application/pdf",
            printer.Disposal(disposal, context.HasPermission(FixedAssetsPermissions.AssetViewValues), warehouse, company));
    }
}
