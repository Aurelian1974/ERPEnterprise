using System.Globalization;
using Erp.Core.Contracts;
using Erp.FixedAssets.Domain;
using FluentValidation;

namespace Erp.FixedAssets.Application.Register;

/// <summary>Portul etichetelor obiectelor de inventar (fa.usp_InUseLabel_Print). Erorile SQL: 65015 pozitia sau formatul inexistent.</summary>
public interface IInUseLabelStore
{
    Task<(IReadOnlyList<LabelFormatRow> Formats, IReadOnlyList<AssetLabelRow> Labels)> PrintAsync(int companyId, int userId,
        IReadOnlyCollection<long> recordIds, int? labelFormatId, LabelOutput output, short copies, CancellationToken ct);
}

/// <summary>
/// Tipareste etichetele pozitiilor in folosinta alese, in acelasi format ca la mijloacele fixe, si jurnalizeaza tiparirea (02.15 M7 4.3, pasul M7.7a;
/// plan 5.1, E9b; decizia responsabilului proiectului din 13.12.2026). Codul etichetei e codul pozitiei din lista de inventar.
/// </summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.LabelPrint)]
[Audited("FixedAssets.InUseRecord.PrintLabels")]
public sealed record PrintInUseLabels(IReadOnlyList<long> RecordIds, LabelOutput Output = LabelOutput.Pdf, short Copies = 1, int? LabelFormatId = null)
    : ICommand<ExportedFile>;

internal sealed class PrintInUseLabelsValidator : AbstractValidator<PrintInUseLabels>
{
    public PrintInUseLabelsValidator()
    {
        RuleFor(x => x.RecordIds).NotEmpty().Must(ids => ids.Count <= 500).WithName("recordIds").WithMessage("Alegeți între 1 și 500 de poziții.");
        RuleFor(x => x.Copies).InclusiveBetween((short)1, (short)100).WithName("copies").WithMessage("Numărul de exemplare este între 1 și 100.");
        RuleFor(x => x.Output).IsInEnum().WithName("output").WithMessage("Ieșirea etichetelor nu este recunoscută.");
    }
}

internal sealed class PrintInUseLabelsHandler(IInUseLabelStore store, IAssetLabelPrinter printer, ICurrentContext context, TimeProvider time,
    IAuditScope audit) : ICommandHandler<PrintInUseLabels, ExportedFile>
{
    public async Task<ExportedFile> Handle(PrintInUseLabels request, CancellationToken cancellationToken)
    {
        var ids = request.RecordIds.Distinct().ToList();
        var (formats, labels) = await store.PrintAsync(context.CompanyId, context.UserId, ids, request.LabelFormatId, request.Output, request.Copies,
            cancellationToken).ConfigureAwait(false);
        var layouts = formats.ToDictionary(f => f.Id, f => new LabelLayout(f.Code, LabelLayout.ParseSymbology(f.Symbology), f.WidthMm, f.HeightMm,
            LabelLayout.ParseFields(f.Fields)));
        if (labels.FirstOrDefault(l => layouts[l.LabelFormatId].Symbology == LabelSymbology.Code128 && !Code128.CanEncode(l.InventoryNumber)) is { } bad)
        {
            throw new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["recordIds"] = [$"Codul {bad.InventoryNumber} nu se poate coda în Code 128; alegeți un format QR."],
            });
        }

        var groups = labels.GroupBy(l => l.LabelFormatId)
            .Select(g => (Layout: layouts[g.Key], Labels: (IReadOnlyList<LabelContent>)[.. g.Select(l => LabelText.Content(l, layouts[g.Key]))]))
            .ToList();
        audit.Describe("FixedAssets.InUseRecord", ids.Count == 1 ? ids[0] : null, new { RecordIds = ids, request.Output, request.Copies });

        var stamp = BusinessDay.Today(time).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var name = ids.Count == 1 ? $"eticheta-{labels[0].InventoryNumber.Replace(' ', '-')}" : $"etichete-ob-{stamp}";
        return request.Output == LabelOutput.Zpl
            ? new ExportedFile($"{name}.zpl", "text/plain; charset=utf-8",
                System.Text.Encoding.UTF8.GetBytes(string.Concat(groups.Select(g => ZplLabels.Render(g.Layout, g.Labels, request.Copies)))))
            : new ExportedFile($"{name}.pdf", "application/pdf", printer.Print(groups, request.Copies));
    }
}
