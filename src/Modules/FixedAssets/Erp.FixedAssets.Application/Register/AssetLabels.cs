using System.Globalization;
using Erp.Core.Contracts;
using Erp.FixedAssets.Domain;
using FluentValidation;

namespace Erp.FixedAssets.Application.Register;

// Etichetele fiselor (02.15 M2 3.10, M1 3.10; pasul M2.7g): tiparite din fisa sau din lista, in formatul grupei (sau cel ales), ca PDF (pagini A4 de
// etichete, QuestPDF) sau ca sablon ZPL pentru imprimanta de etichete. Fiecare tiparire se jurnalizeaza pe fisa (de cine, cate, prima sau retiparire).

/// <summary>Iesirea etichetelor: 1 PDF (A4), 2 ZPL (imprimanta de etichete).</summary>
public enum LabelOutput : byte
{
    Pdf = 1,
    Zpl = 2,
}

/// <summary>Un format folosit la tiparire, asa cum vine din SQL.</summary>
public sealed record LabelFormatRow(int Id, string Code, string Symbology, decimal WidthMm, decimal HeightMm, string? Fields);

/// <summary>O eticheta de tiparit, asa cum vine din SQL.</summary>
public sealed record AssetLabelRow(long AssetId, int LabelFormatId, string InventoryNumber, string Name, string CompanyName, string? LocationName,
    DateOnly? CommissioningDate);

/// <summary>O tiparire din jurnalul fisei. Output: 1 PDF, 2 ZPL.</summary>
public sealed record AssetLabelPrintDto(DateTime PrintedAt, string PrintedBy, string LabelFormatCode, byte Output, short Copies, bool IsReprint);

/// <summary>Portul etichetelor (fa.usp_AssetLabel_Print, _History). Erorile SQL: 65015 fisa sau formatul inexistent, 65122 fisa fara numar sau inactiva.</summary>
public interface IAssetLabelStore
{
    Task<(IReadOnlyList<LabelFormatRow> Formats, IReadOnlyList<AssetLabelRow> Labels)> PrintAsync(int companyId, int userId, IReadOnlyCollection<long> assetIds,
        int? labelFormatId, LabelOutput output, short copies, CancellationToken ct);

    Task<IReadOnlyList<AssetLabelPrintDto>> HistoryAsync(int companyId, long assetId, CancellationToken ct);
}

/// <summary>PDF-ul etichetelor: pagini A4 cu etichetele asezate pe randuri, la dimensiunea formatului, fiecare de Copies ori.</summary>
public interface IAssetLabelPrinter
{
    byte[] Print(IReadOnlyList<(LabelLayout Layout, IReadOnlyList<LabelContent> Labels)> groups, int copies);
}

/// <summary>Tipareste etichetele fiselor alese si jurnalizeaza tiparirea (M2 3.10).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.LabelPrint)]
[Audited("FixedAssets.Asset.PrintLabels")]
public sealed record PrintAssetLabels(IReadOnlyList<long> AssetIds, LabelOutput Output = LabelOutput.Pdf, short Copies = 1, int? LabelFormatId = null)
    : ICommand<ExportedFile>;

/// <summary>Jurnalul etichetelor unei fise (cine, cand, cate).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record GetAssetLabelHistory(long AssetId) : IQuery<IReadOnlyList<AssetLabelPrintDto>>;

internal sealed class PrintAssetLabelsValidator : AbstractValidator<PrintAssetLabels>
{
    public PrintAssetLabelsValidator()
    {
        RuleFor(x => x.AssetIds).NotEmpty().Must(ids => ids.Count <= 500).WithName("assetIds").WithMessage("Alegeți între 1 și 500 de fișe.");
        RuleFor(x => x.Copies).InclusiveBetween((short)1, (short)100).WithName("copies").WithMessage("Numărul de exemplare este între 1 și 100.");
        RuleFor(x => x.Output).IsInEnum().WithName("output").WithMessage("Ieșirea etichetelor nu este recunoscută.");
    }
}

/// <summary>Randurile de text ale etichetei, din campurile formatului (M1 3.10).</summary>
public static class LabelText
{
    /// <summary>Continutul etichetei; cu adresa aplicatiei (linkBase), QR-ul fisei poarta linkul spre ea (plan 5.3, punctul 9).</summary>
    public static LabelContent Content(AssetLabelRow row, LabelLayout layout, string? linkBase = null)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(layout);
        var lines = new List<string>();
        foreach (var field in layout.Fields)
        {
            var text = field switch
            {
                "InventoryNumber" => row.InventoryNumber,
                "Name" => row.Name,
                "Company" => row.CompanyName,
                "Location" => row.LocationName,
                "CommissioningDate" => row.CommissioningDate is { } d ? $"PIF {d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}" : null,
                _ => null,
            };
            if (!string.IsNullOrWhiteSpace(text))
            {
                lines.Add(text);
            }
        }

        return new LabelContent(row.InventoryNumber, lines, row.Name, layout.Symbology == LabelSymbology.Qr ? LabelPayload.AssetLink(linkBase, row.InventoryNumber) : null);
    }
}

/// <summary>
/// Previzualizarea unui format de eticheta, si nesalvat (plan 5.1, sesiunea 6 E10): o eticheta de proba (MF 000001, denumirea si locul de exemplu,
/// firma curenta, PIF azi) cu simbologia, dimensiunile si campurile date, ca PDF. Nu jurnalizeaza nicio tiparire.
/// </summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.NomenclatureManage)]
public sealed record PreviewLabelFormat(string Symbology, decimal WidthMm, decimal HeightMm, string? Fields) : IQuery<ExportedFile>;

internal sealed class PreviewLabelFormatValidator : AbstractValidator<PreviewLabelFormat>
{
    public PreviewLabelFormatValidator()
    {
        RuleFor(x => x.Symbology).Must(s => s is "Code128" or "QR" or "DataMatrix").WithName("symbology").WithMessage("Simbologia nu este recunoscută.");
        RuleFor(x => x.WidthMm).InclusiveBetween(10m, 200m).WithName("widthMm").WithMessage("Dimensiunile etichetei sunt între 10 și 200 mm.");
        RuleFor(x => x.HeightMm).InclusiveBetween(10m, 200m).WithName("heightMm").WithMessage("Dimensiunile etichetei sunt între 10 și 200 mm.");
    }
}

internal sealed class PreviewLabelFormatHandler(IAssetLabelPrinter printer, ICompanyDirectory companies, ICurrentContext context, TimeProvider time)
    : IQueryHandler<PreviewLabelFormat, ExportedFile>
{
    public async Task<ExportedFile> Handle(PreviewLabelFormat request, CancellationToken cancellationToken)
    {
        var today = BusinessDay.Today(time);
        var company = await companies.GetAtAsync(context.CompanyId, today, cancellationToken).ConfigureAwait(false);
        var layout = new LabelLayout("PREVIEW", LabelLayout.ParseSymbology(request.Symbology), request.WidthMm, request.HeightMm,
            LabelLayout.ParseFields(request.Fields));
        var sample = new AssetLabelRow(0, 0, "MF 000001", "Stivuitor electric (exemplu)", company.Name, "Sediu (exemplu)", today);
        return new ExportedFile("previzualizare-eticheta.pdf", "application/pdf", printer.Print([(layout, [LabelText.Content(sample, layout)])], 1));
    }
}

internal sealed class AssetLabelHandlers(IAssetLabelStore store, IAssetLabelPrinter printer, Configuration.IFixedAssetConfigurationStore configuration,
    ICurrentContext context, TimeProvider time, IAuditScope audit)
    : ICommandHandler<PrintAssetLabels, ExportedFile>, IQueryHandler<GetAssetLabelHistory, IReadOnlyList<AssetLabelPrintDto>>
{
    public async Task<ExportedFile> Handle(PrintAssetLabels request, CancellationToken cancellationToken)
    {
        var ids = request.AssetIds.Distinct().ToList();
        var (formats, labels) = await store.PrintAsync(context.CompanyId, context.UserId, ids, request.LabelFormatId, request.Output, request.Copies,
            cancellationToken).ConfigureAwait(false);
        var layouts = formats.ToDictionary(f => f.Id, f => new LabelLayout(f.Code, LabelLayout.ParseSymbology(f.Symbology), f.WidthMm, f.HeightMm,
            LabelLayout.ParseFields(f.Fields)));
        if (labels.FirstOrDefault(l => layouts[l.LabelFormatId].Symbology == LabelSymbology.Code128 && !Code128.CanEncode(l.InventoryNumber)) is { } bad)
        {
            throw Invalid("assetIds", $"Numărul de inventar {bad.InventoryNumber} nu se poate coda în Code 128; alegeți un format QR.");
        }

        var linkBase = (await configuration.GetSettingsAsync(context.CompanyId, cancellationToken).ConfigureAwait(false))?.LabelLinkBaseUrl;
        var groups = labels.GroupBy(l => l.LabelFormatId)
            .Select(g => (Layout: layouts[g.Key], Labels: (IReadOnlyList<LabelContent>)[.. g.Select(l => LabelText.Content(l, layouts[g.Key], linkBase))]))
            .ToList();
        audit.Describe("FixedAssets.Asset", ids.Count == 1 ? ids[0] : null, new { AssetIds = ids, request.Output, request.Copies, Formats = layouts.Values.Select(l => l.Code) });

        var stamp = BusinessDay.Today(time).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var name = ids.Count == 1 ? $"eticheta-{labels[0].InventoryNumber.Replace(' ', '-')}" : $"etichete-{stamp}";
        return request.Output == LabelOutput.Zpl
            ? new ExportedFile($"{name}.zpl", "text/plain; charset=utf-8",
                System.Text.Encoding.UTF8.GetBytes(string.Concat(groups.Select(g => ZplLabels.Render(g.Layout, g.Labels, request.Copies)))))
            : new ExportedFile($"{name}.pdf", "application/pdf", printer.Print(groups, request.Copies));
    }

    public Task<IReadOnlyList<AssetLabelPrintDto>> Handle(GetAssetLabelHistory request, CancellationToken cancellationToken) =>
        store.HistoryAsync(context.CompanyId, request.AssetId, cancellationToken);

    private static ErpValidationException Invalid(string field, string message) =>
        new(new Dictionary<string, string[]>(StringComparer.Ordinal) { [field] = [message] });
}
