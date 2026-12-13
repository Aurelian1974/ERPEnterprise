using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Application.Operations;

// Procesul-verbal de reevaluare tiparit (02.15 M4 3.2, raspunsul 6 al expertului contabil; plan 5.1, E12): fisele pe regim cu valoarea neta dinainte,
// valoarea justa si efectul (bruta, amortizarea, deprecierea, rezerva, rezultatul). Pentru fisele cu valoarea neta zero se tipareste textul politicii
// contabile din setarile firmei (RevaluationPolicyText).

/// <summary>Un rand al procesului-verbal: o fisa pe un regim. Rezultatul: pozitiv venit (7813), negativ cheltuiala (6813).</summary>
public sealed record RevaluationReportLine(string InventoryNumber, string AssetName, string BookCode, decimal NetBefore, decimal FairValue,
    decimal GrossDelta, decimal DepreciationDelta, decimal ImpairmentDelta, decimal ReserveDelta, decimal? ReplacementCost)
{
    public decimal Result => GrossDelta - DepreciationDelta - ImpairmentDelta - ReserveDelta;

    public bool ZeroNet => NetBefore == 0m;
}

/// <summary>Procesul-verbal al unei reevaluari (ocazionale sau in masa); ciorna se tipareste marcata, cu efectul calculat ca la validare.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetViewValues)]
public sealed record PrintRevaluationReport(long Id) : IQuery<ExportedFile>;

public static class RevaluationReport
{
    private static readonly string[] BookOrder = [AssetBooks.Book, AssetBooks.Tax, AssetBooks.Ifrs];

    /// <summary>Ciorna: soldurile curente si efectul calculat de RevaluationCalculator (aceleasi randuri ca previzualizarea).</summary>
    public static IReadOnlyList<RevaluationReportLine> FromPreview(AssetValueChangeData document, IReadOnlyList<RevaluationInputRow> rows,
        IReadOnlyList<RevaluationBookDelta> deltas)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(deltas);
        var lineOf = document.Lines.ToDictionary(l => l.Id);
        var deltaOf = deltas.ToDictionary(d => (d.LineId, d.BookCode));
        return [.. rows.Where(r => lineOf.ContainsKey(r.LineId) && deltaOf.ContainsKey((r.LineId, r.BookCode)))
            .OrderBy(r => lineOf[r.LineId].LineNumber).ThenBy(r => Order(r.BookCode))
            .Select(r =>
            {
                var line = lineOf[r.LineId];
                var d = deltaOf[(r.LineId, r.BookCode)];
                return new RevaluationReportLine(line.InventoryNumber, line.AssetName, r.BookCode, r.GrossValue - r.AccumulatedDepreciation - r.Impairment,
                    r.FairValue, d.GrossDelta, d.DepreciationDelta, d.ImpairmentDelta, d.ReserveDelta, line.ReplacementCost);
            })];
    }

    /// <summary>
    /// Documentul validat sau stornat: efectul din jurnal (sumele documentului, fara randurile de storno) si valoarea neta dinainte = valoarea justa -
    /// efectul net (valoarea justa e RecoverableValue pe linie). Regimurile fara efect raman afara, in afara de BOOK (un regim fiscal neafectat de
    /// reevaluare nu apare).
    /// </summary>
    public static IReadOnlyList<RevaluationReportLine> FromBooks(AssetValueChangeData document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return [.. document.Lines.Where(l => l.RecoverableValue is not null).OrderBy(l => l.LineNumber)
            .SelectMany(l => document.Books
                .Where(b => b.AssetId == l.AssetId && (l.BookCode is null || b.BookCode == l.BookCode))
                .Where(b => b.BookCode == AssetBooks.Book || b.DocumentGrossDelta != 0m || b.DocumentDepreciationDelta != 0m
                    || b.DocumentImpairmentDelta != 0m || b.DocumentReserveDelta != 0m)
                .OrderBy(b => Order(b.BookCode))
                .Select(b =>
                {
                    var fair = l.RecoverableValue!.Value;
                    var netEffect = b.DocumentGrossDelta - b.DocumentDepreciationDelta - b.DocumentImpairmentDelta;
                    var posted = netEffect != 0m || b.DocumentReserveDelta != 0m || b.DocumentGrossDelta != 0m;
                    return new RevaluationReportLine(l.InventoryNumber, l.AssetName, b.BookCode, posted ? fair - netEffect : b.NetValue, fair,
                        b.DocumentGrossDelta, b.DocumentDepreciationDelta, b.DocumentImpairmentDelta, b.DocumentReserveDelta, l.ReplacementCost);
                }))];
    }

    private static int Order(string bookCode)
    {
        var i = Array.IndexOf(BookOrder, bookCode);
        return i < 0 ? BookOrder.Length : i;
    }
}

internal sealed class PrintRevaluationReportHandler(IAssetValueChangeStore store, IFixedAssetConfigurationStore configuration, IPrecisionService precision,
    IOperationFormPrinter printer, ICompanyDirectory companies, ICurrentContext context) : IQueryHandler<PrintRevaluationReport, ExportedFile>
{
    public async Task<ExportedFile> Handle(PrintRevaluationReport request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ValueChangeRules.NotFound();
        if (document.ChangeKind != ValueChangeKinds.Revaluation)
        {
            throw ValueChangeRules.Invalid("Procesul-verbal de reevaluare se tipărește numai pentru reevaluări.");
        }

        IReadOnlyList<RevaluationReportLine> lines;
        if (document.Status == 1)
        {
            var (method, rows) = await store.RevaluationInputsAsync(context.CompanyId, document.Id, cancellationToken, preview: true).ConfigureAwait(false);
            var info = await precision.ResolveAsync(context.CompanyId, null, null, cancellationToken).ConfigureAwait(false);
            lines = RevaluationReport.FromPreview(document, rows,
                [.. rows.Select(r => RevaluationCalculator.Compute(r, method, v => precision.RoundAmount(v, info)))]);
        }
        else
        {
            lines = RevaluationReport.FromBooks(document);
        }

        var settings = await configuration.GetSettingsAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var company = await companies.GetAtAsync(context.CompanyId, document.DocumentDate, cancellationToken).ConfigureAwait(false);
        var number = document.Number is null
            ? $"ciorna-{document.Id}"
            : string.Concat(document.Number.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '-'));
        return new ExportedFile($"pv-reevaluare-{number}.pdf", "application/pdf",
            printer.Revaluation(document, lines, settings?.RevaluationPolicyText, company));
    }
}
