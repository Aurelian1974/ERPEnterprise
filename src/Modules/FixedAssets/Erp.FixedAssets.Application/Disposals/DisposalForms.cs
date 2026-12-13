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

/// <summary>
/// Decizia de imputare tiparita din lipsa la inventar (02.15 M5 3.5, macheta m5-04, pasul M5.6; plan 5.1, E15): o pagina pe persoana imputata (angajat sau
/// tert), cu bunurile, sumele fara TVA, scadentele si actul de imputare, plus semnaturile. Numai cu dreptul de valori; lipsa fara imputari e refuzata.
/// </summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetViewValues)]
public sealed record PrintChargeDecision(long Id) : IQuery<ExportedFile>;

internal sealed class PrintChargeDecisionHandler(IAssetDisposalStore store, IOperationFormPrinter printer, ICompanyDirectory companies,
    ICurrentContext context) : IQueryHandler<PrintChargeDecision, ExportedFile>
{
    public async Task<ExportedFile> Handle(PrintChargeDecision request, CancellationToken cancellationToken)
    {
        var disposal = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Ieșirea nu există în firma curentă.");
        if (!disposal.Charges.Any(c => c.Treatment == ShortageTreatments.Imputed && c.Amount is > 0m))
        {
            throw new ErpException(ErpErrorKind.Validation, OperationErrorCodes.Invalid,
                "Ieșirea nu are bunuri imputate cu sumă: decizia de imputare nu are ce cuprinde.");
        }

        var company = await companies.GetAtAsync(context.CompanyId, disposal.DocumentDate, cancellationToken).ConfigureAwait(false);
        var name = disposal.Number is null ? $"ciorna-{disposal.Id}" : string.Concat(disposal.Number.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '-'));
        return new ExportedFile($"decizie-imputare-{name}.pdf", "application/pdf", printer.ChargeDecision(disposal, company));
    }
}
