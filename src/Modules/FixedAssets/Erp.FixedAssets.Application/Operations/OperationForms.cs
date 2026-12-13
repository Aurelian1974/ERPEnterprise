using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Domain;

namespace Erp.FixedAssets.Application.Operations;

// Formularele M4 tiparite (02.15 M4 3.1, 3.3, 3.4; pasul M4.10): bonul de miscare a mijloacelor fixe 14-2-3A (modelul din anexa 3 la OMFP 2634/2015),
// procesul-verbal de conservare si procesul-verbal de compunere sau descompunere. PDF-ul il face gazda (QuestPDF), la cerere, din documentul salvat.

/// <summary>Valoarea bruta BOOK curenta a unei fise (valoarea de inventar din bon).</summary>
public sealed record AssetBookGross(long AssetId, decimal GrossValue);

/// <summary>Portul valorilor de inventar pentru formulare (fa.usp_Asset_BookGross).</summary>
public interface IOperationFormStore
{
    Task<IReadOnlyList<AssetBookGross>> BookGrossAsync(int companyId, IReadOnlyCollection<long> assetIds, CancellationToken ct);
}

/// <summary>Tiparirea formularelor M4; Values = null cand utilizatorul nu are dreptul de valori (coloana ramane goala).</summary>
public interface IOperationFormPrinter
{
    byte[] Transfer(AssetTransferDto transfer, IReadOnlyDictionary<long, decimal>? values, CompanySnapshotDto company);

    byte[] Conservation(AssetConservationData conservation, bool showValues, CompanySnapshotDto company);

    byte[] Restructure(AssetRestructureData restructure, bool showValues, CompanySnapshotDto company);

    /// <summary>Procesul-verbal de scoatere din functiune 14-2-3/aA (M5.2); warehouseName = gestiunea in care au intrat materialele recuperate.</summary>
    byte[] Disposal(Disposals.AssetDisposalData disposal, bool showValues, string? warehouseName, CompanySnapshotDto company);

    /// <summary>Procesul-verbal de scoatere din folosinta a obiectelor de inventar (M6.3): casarea sau lipsa, cu comisia si materialele recuperate.</summary>
    byte[] InUseWriteOff(InUse.InUseOperationData operation, string? warehouseName, CompanySnapshotDto company);

    /// <summary>Decizia de imputare a lipsei (macheta m5-04; plan 5.1, E15): o pagina pe persoana imputata.</summary>
    byte[] ChargeDecision(Disposals.AssetDisposalData disposal, CompanySnapshotDto company);

    /// <summary>Procesul-verbal de reevaluare (plan 5.1, E12); policyText = politica contabila tiparita la fisele cu valoarea neta zero.</summary>
    byte[] Revaluation(AssetValueChangeData revaluation, IReadOnlyList<RevaluationReportLine> lines, string? policyText, CompanySnapshotDto company);
}

/// <summary>Bonul de miscare 14-2-3A al bonului (de regula validat; ciorna se tipareste marcata).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record PrintAssetTransfer(long Id) : IQuery<ExportedFile>;

/// <summary>Procesul-verbal de punere in conservare sau de repunere in functiune.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record PrintAssetConservation(long Id) : IQuery<ExportedFile>;

/// <summary>Procesul-verbal de compunere sau descompunere.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record PrintAssetRestructure(long Id) : IQuery<ExportedFile>;

internal sealed class OperationFormHandlers(IAssetTransferStore transfers, IAssetConservationStore conservations, IAssetRestructureStore restructures,
    IOperationFormStore store, IOperationFormPrinter printer, ICompanyDirectory companies, ICurrentContext context)
    : IQueryHandler<PrintAssetTransfer, ExportedFile>, IQueryHandler<PrintAssetConservation, ExportedFile>, IQueryHandler<PrintAssetRestructure, ExportedFile>
{
    private const string Pdf = "application/pdf";

    public async Task<ExportedFile> Handle(PrintAssetTransfer request, CancellationToken cancellationToken)
    {
        var transfer = await transfers.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Bonul de mișcare nu există în firma curentă.");
        IReadOnlyDictionary<long, decimal>? values = null;
        if (context.HasPermission(FixedAssetsPermissions.AssetViewValues))
        {
            var rows = await store.BookGrossAsync(context.CompanyId, [.. transfer.Lines.Select(l => l.AssetId).Distinct()], cancellationToken)
                .ConfigureAwait(false);
            values = rows.ToDictionary(r => r.AssetId, r => r.GrossValue);
        }

        var company = await CompanyAsync(transfer.DocumentDate, cancellationToken).ConfigureAwait(false);
        return new ExportedFile($"bon-miscare-{FileName(transfer.Number, transfer.Id)}.pdf", Pdf, printer.Transfer(transfer, values, company));
    }

    public async Task<ExportedFile> Handle(PrintAssetConservation request, CancellationToken cancellationToken)
    {
        var conservation = await conservations.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Conservarea nu există în firma curentă.");
        var company = await CompanyAsync(conservation.DocumentDate, cancellationToken).ConfigureAwait(false);
        return new ExportedFile($"pv-conservare-{FileName(conservation.Number, conservation.Id)}.pdf", Pdf,
            printer.Conservation(conservation, context.HasPermission(FixedAssetsPermissions.AssetViewValues), company));
    }

    public async Task<ExportedFile> Handle(PrintAssetRestructure request, CancellationToken cancellationToken)
    {
        var restructure = await restructures.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Compunerea sau descompunerea nu există în firma curentă.");
        var company = await CompanyAsync(restructure.DocumentDate, cancellationToken).ConfigureAwait(false);
        var kind = restructure.RestructureKind == RestructureKinds.Merge ? "compunere" : "descompunere";
        return new ExportedFile($"pv-{kind}-{FileName(restructure.Number, restructure.Id)}.pdf", Pdf,
            printer.Restructure(restructure, context.HasPermission(FixedAssetsPermissions.AssetViewValues), company));
    }

    private static string FileName(string? number, long id) =>
        number is null ? $"ciorna-{id}" : string.Concat(number.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '-'));

    /// <summary>Datele firmei la data documentului (core.usp_Company_At: inaintea primei versiuni, cea mai veche).</summary>
    private Task<CompanySnapshotDto> CompanyAsync(DateOnly date, CancellationToken ct) => companies.GetAtAsync(context.CompanyId, date, ct);
}
