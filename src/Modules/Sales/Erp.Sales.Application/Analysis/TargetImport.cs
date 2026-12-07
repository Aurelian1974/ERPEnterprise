using System.Globalization;
using Erp.Core.Contracts;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.Analysis;

// Vanzari V7 (02.03, V7 3.3, 10): importul tintelor lunii din Excel si exportul raportului de vanzari si marja in Excel (pe langa CSV).

/// <summary>Foaia de import a tintelor: dimensiunea, codul (agent, zona, echipa, grupa de articole, canal, client), masura si valoarea.</summary>
public static class TargetSheet
{
    public const string SheetName = "Ținte";
    public const int MaxRows = 5000;

    public static readonly IReadOnlyList<string> Dimensions = ["Agent", "Zonă", "Echipă", "Grupă de articole", "Canal", "Client"];
    public static readonly IReadOnlyList<string> Measures = ["Vânzare netă", "Marjă", "Cantitate", "Clienți activi"];

    public static readonly IReadOnlyList<SpreadsheetColumn> Columns =
    [
        new("Dimension", "Dimensiune", true, "Agent"),
        new("Code", "Cod (agent, zonă, grupă, canal; clientul: cod sau CUI)", true, "AG01"),
        new("Measure", "Măsură", true, "Vânzare netă"),
        new("Value", "Valoare țintă", true, "150000"),
    ];

    public static readonly IReadOnlyList<SpreadsheetList> Lists =
        [new("Dimensiuni", Dimensions, ["Dimension"]), new("Măsuri", Measures, ["Measure"])];

    /// <summary>Pozitia in lista (1…n), fara diferenta de majuscule; 0 = necunoscut.</summary>
    public static byte Find(IReadOnlyList<string> values, string? text)
    {
        var value = (text ?? string.Empty).Trim();
        for (var i = 0; i < values.Count; i++)
        {
            if (string.Equals(values[i], value, StringComparison.OrdinalIgnoreCase))
            {
                return (byte)(i + 1);
            }
        }

        return 0;
    }

    /// <summary>Valoarea cu virgula zecimala (formatul romanesc) sau cu punct; spatiile si punctele de mii din forma romaneasca sunt acceptate.</summary>
    public static decimal? Number(string? text)
    {
        var value = (text ?? string.Empty).Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
        if (value.Length == 0)
        {
            return null;
        }

        var ro = CultureInfo.GetCultureInfo("ro-RO");
        if (value.Contains(',', StringComparison.Ordinal) && decimal.TryParse(value, NumberStyles.Number, ro, out var roValue))
        {
            return roValue;
        }

        return decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var plain) ? plain : null;
    }
}

public sealed record TargetImportIssueDto(int Row, string? Code, string Message);

/// <summary>Rezultatul importului: randurile citite, cele valide, cele cu erori si cele salvate (0 la verificare sau cand exista erori).</summary>
public sealed record TargetImportDto(int TotalRows, int ValidRows, int ErrorRows, int ImportedRows, IReadOnlyList<TargetImportIssueDto> Errors);

/// <summary>Sablonul Excel al tintelor.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.TargetManage)]
public sealed record GetSalesTargetTemplate : IQuery<byte[]>;

/// <summary>
/// Importa tintele lunii din Excel: fiecare rand pune (sau inlocuieste) tinta dimensiunii si masurii; valoarea goala sterge tinta. Fisierul cu macar un
/// rand gresit nu se salveaza deloc (se corecteaza si se reia). Confirm = false doar verifica.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.TargetManage)]
[Audited("Sales.Target.Import")]
public sealed record ImportSalesTargets(int Year, int Month, string FileName, string FileBase64, bool Confirm) : ICommand<TargetImportDto>;

/// <summary>Raportul „Vanzari si marja” in Excel, cu aceleasi coloane ca pe ecran (fara Sales.Report.ViewMargin, fara cost si marja).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReportView)]
public sealed record ExportSalesMarginExcel(DateOnly From, DateOnly To, byte GroupBy = 1) : IQuery<byte[]>;

internal sealed class GetSalesTargetTemplateHandler(ISpreadsheetFiles files) : IQueryHandler<GetSalesTargetTemplate, byte[]>
{
    public Task<byte[]> Handle(GetSalesTargetTemplate request, CancellationToken cancellationToken) =>
        Task.FromResult(files.Write(TargetSheet.SheetName, TargetSheet.Columns, [TargetSheet.Columns.Select(c => (string?)c.Example).ToList()], TargetSheet.Lists));
}

internal sealed class ImportSalesTargetsHandler(ISpreadsheetFiles files, ISalesAnalysisStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<ImportSalesTargets, TargetImportDto>
{
    private const int MaxFileBytes = 10 * 1024 * 1024;

    public async Task<TargetImportDto> Handle(ImportSalesTargets request, CancellationToken cancellationToken)
    {
        if (request.Month is < 1 or > 12 || request.Year is < 2000 or > 2100)
        {
            throw new ErpValidationException(new Dictionary<string, string[]> { ["month"] = ["Luna nu este validă."] });
        }

        byte[] content;
        try
        {
            content = Convert.FromBase64String(request.FileBase64 ?? string.Empty);
        }
        catch (FormatException)
        {
            throw File("Fișierul nu a putut fi citit.");
        }

        if (content.Length == 0 || content.Length > MaxFileBytes)
        {
            throw File("Fișierul este gol sau depășește 10 MB.");
        }

        var rows = files.Read(TargetSheet.SheetName, TargetSheet.Columns, content);
        if (rows.Count > TargetSheet.MaxRows)
        {
            throw File($"Fișierul are peste {TargetSheet.MaxRows} de rânduri.");
        }

        var errors = new List<TargetImportIssueDto>();
        var parsed = new List<(int Row, byte Dimension, string Code, byte Measure, decimal? Value)>();
        foreach (var row in rows)
        {
            var code = (row.Values[1] ?? string.Empty).Trim();
            var dimension = TargetSheet.Find(TargetSheet.Dimensions, row.Values[0]);
            var measure = TargetSheet.Find(TargetSheet.Measures, row.Values[2]);
            var value = TargetSheet.Number(row.Values[3]);
            var message = dimension == 0 ? "Dimensiunea nu este în listă."
                : code.Length is 0 or > 50 ? "Codul lipsește sau are peste 50 de caractere."
                : measure == 0 ? "Măsura nu este în listă."
                : !string.IsNullOrWhiteSpace(row.Values[3]) && value is null ? "Valoarea nu este un număr."
                : value < 0 ? "Valoarea nu poate fi negativă."
                : null;
            if (message is not null)
            {
                errors.Add(new TargetImportIssueDto(row.RowNumber, code.Length == 0 ? null : code, message));
                continue;
            }

            parsed.Add((row.RowNumber, dimension, code, measure, value));
        }

        var ids = await store.ResolveTargetCodesAsync(context.CompanyId, [.. parsed.Select(p => (p.Row, p.Dimension, p.Code))], cancellationToken)
            .ConfigureAwait(false);
        var targets = new List<SalesTargetInput>();
        var seen = new HashSet<(byte, int, byte)>();
        foreach (var p in parsed)
        {
            if (!ids.TryGetValue(p.Row, out var id) || id is not { } dimensionId)
            {
                errors.Add(new TargetImportIssueDto(p.Row, p.Code, $"Codul nu există pentru dimensiunea „{TargetSheet.Dimensions[p.Dimension - 1]}”."));
            }
            else if (!seen.Add((p.Dimension, dimensionId, p.Measure)))
            {
                errors.Add(new TargetImportIssueDto(p.Row, p.Code, "Ținta apare de două ori în fișier."));
            }
            else
            {
                targets.Add(new SalesTargetInput(p.Dimension, dimensionId, p.Measure, p.Value));
            }
        }

        var imported = 0;
        if (request.Confirm && errors.Count == 0 && targets.Count > 0)
        {
            await store.SaveTargetsAsync(context.CompanyId, request.Year, request.Month, targets, context.UserId, cancellationToken).ConfigureAwait(false);
            imported = targets.Count;
            audit.Describe("Sales.Target", null, new { request.Year, request.Month, request.FileName, Imported = imported });
        }

        return new TargetImportDto(rows.Count, targets.Count, errors.Select(e => e.Row).Distinct().Count(), imported, [.. errors.OrderBy(e => e.Row)]);
    }

    private static ErpValidationException File(string message) => new(new Dictionary<string, string[]> { ["file"] = [message] });
}

internal sealed class ExportSalesMarginExcelHandler(ISalesAnalysisStore store, SalesAnalysisAccess access, ICurrentContext context, ISpreadsheetFiles files)
    : IQueryHandler<ExportSalesMarginExcel, byte[]>
{
    public async Task<byte[]> Handle(ExportSalesMarginExcel request, CancellationToken cancellationToken)
    {
        var report = await new GetSalesMarginHandler(store, access, context)
            .Handle(new GetSalesMargin(request.From, request.To, request.GroupBy), cancellationToken).ConfigureAwait(false);
        var columns = new List<SpreadsheetColumn>
        {
            new("Name", "Denumire", false, string.Empty), new("Qty", "Cantitate", false, string.Empty), new("Net", "Vânzare netă", false, string.Empty),
            new("Collected", "Încasat", false, string.Empty),
        };
        if (report.ShowsMargin)
        {
            columns.AddRange([new("Cost", "Cost", false, string.Empty), new("Margin", "Marjă", false, string.Empty), new("MarginPct", "Marjă %", false, string.Empty)]);
        }

        var rows = report.Rows.Append(report.Total with { Name = "Total" }).Select(r =>
        {
            var values = new List<string?> { r.Name ?? "—", Text(r.QtyBase), Text(r.NetAmountRon), Text(r.CollectedAmountRon) };
            if (report.ShowsMargin)
            {
                values.AddRange([Text(r.CostAmountRon ?? 0m), Text(r.MarginRon ?? 0m), Text(r.MarginPct ?? 0m)]);
            }

            return (IReadOnlyList<string?>)values;
        }).ToList();
        return files.Write("Vânzări și marjă", columns, rows, []);
    }

    private static string Text(decimal value) => value.ToString("0.00", CultureInfo.GetCultureInfo("ro-RO"));
}
