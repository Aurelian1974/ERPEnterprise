using System.Globalization;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Register;
using Erp.FixedAssets.Domain;

namespace Erp.FixedAssets.Application.Counts;

/// <summary>
/// Etichetele locatiilor unui inventar, ca PDF (02.15 M7 3.2; pasul M7.2; plan 5.1, E20): pe fiecare eticheta codul locatiei (codul de bare citit de
/// pagina de scanare la alegerea locatiei), denumirea locatiei si firma. Formatul ales sau cel implicit; locatiile perimetrului inventarului.
/// </summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountView)]
public sealed record PrintAssetCountLocationLabels(long Id, int? LabelFormatId = null) : IQuery<ExportedFile>;

/// <summary>Textul etichetei unei locatii: codul (si codul de bare), apoi denumirea si firma.</summary>
public static class LocationLabelText
{
    public static LabelContent Content(AssetCountRefDto location, string companyName)
    {
        ArgumentNullException.ThrowIfNull(location);
        return new LabelContent(location.Code, [.. new[] { location.Name, companyName }.Where(t => !string.IsNullOrWhiteSpace(t))]);
    }
}

internal sealed class PrintAssetCountLocationLabelsHandler(IAssetCountStore store, IAssetLabelPrinter printer, ICompanyDirectory companies,
    ICurrentContext context) : IQueryHandler<PrintAssetCountLocationLabels, ExportedFile>
{
    public async Task<ExportedFile> Handle(PrintAssetCountLocationLabels request, CancellationToken cancellationToken)
    {
        var count = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Inventarul nu există în firma curentă.");
        var (found, locations) = await store.LocationLabelsAsync(context.CompanyId, request.Id, request.LabelFormatId, cancellationToken)
            .ConfigureAwait(false);
        var format = found ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Formatul de etichetă nu există sau este inactiv.");
        if (locations.Count == 0)
        {
            throw Invalid("Inventarul nu are locații de etichetat.");
        }

        var layout = new LabelLayout(format.Code, LabelLayout.ParseSymbology(format.Symbology), format.WidthMm, format.HeightMm,
            LabelLayout.ParseFields(format.Fields));
        if (layout.Symbology == LabelSymbology.Code128 && locations.FirstOrDefault(l => !Code128.CanEncode(l.Code)) is { } bad)
        {
            throw Invalid(string.Format(CultureInfo.InvariantCulture, "Codul locației {0} nu se poate coda în Code 128; alegeți un format QR.", bad.Code));
        }

        var company = await companies.GetAtAsync(context.CompanyId, count.CountDate, cancellationToken).ConfigureAwait(false);
        var name = string.Concat(count.Number.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '-'));
        return new ExportedFile($"etichete-locatii-{name}.pdf", "application/pdf",
            printer.Print([(layout, [.. locations.Select(l => LocationLabelText.Content(l, company.Name))])], 1));
    }

    private static ErpValidationException Invalid(string message) =>
        new(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["labelFormatId"] = [message] });
}
