using System.Globalization;
using System.Text;
using Erp.Core.Contracts;
using QuestPDF.Fluent;
using QuestPDF.Helpers;

namespace Erp.Core.Infrastructure.Reports;

/// <summary>
/// IReportExporter (02.01, 3.5; A4.2): Excel prin ISpreadsheetFiles, CSV si PDF (QuestPDF) din acelasi tabel. Numele fisierului se curata de caractere
/// nepermise; PDF-ul are limita de randuri (peste ea: Excel sau CSV), ca sa nu blocheze serverul.
/// </summary>
public sealed class ReportExporter(ISpreadsheetFiles spreadsheets, ICompanyDirectory companies, ICurrentContext context, TimeProvider time) : IReportExporter
{
    public const int MaxPdfRows = 5000;

    public const string ExcelType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public async Task<ExportedFile> ExportAsync(ReportTable table, ReportFormat format, string fileBaseName, DateOnly date, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(table);
        var name = SafeFileName(fileBaseName);
        switch (format)
        {
            case ReportFormat.Excel:
                var sheet = table.SheetName.Length > 31 ? table.SheetName[..31] : table.SheetName;
                var columns = table.Columns.Select(c => new SpreadsheetColumn(c.Key, c.Header, false, string.Empty)).ToList();
                return new ExportedFile($"{name}.xlsx", ExcelType, spreadsheets.Write(sheet, columns, table.Rows, []));
            case ReportFormat.Csv:
                return new ExportedFile($"{name}.csv", "text/csv; charset=utf-8", ReportCsv.Write(table));
            case ReportFormat.Pdf:
                if (table.Rows.Count > MaxPdfRows)
                {
                    throw new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal)
                    {
                        ["format"] = [$"Raportul are {table.Rows.Count} de rânduri; PDF-ul acceptă cel mult {MaxPdfRows}. Folosiți Excel sau CSV."],
                    });
                }

                var company = await companies.GetAtAsync(context.CompanyId, date, ct).ConfigureAwait(false);
                return new ExportedFile($"{name}.pdf", "application/pdf", ReportPdf.Render(company, table, time.GetUtcNow()));
            default:
                throw new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["format"] = ["Formatul de export nu există."] });
        }
    }

    public static string SafeFileName(string name)
    {
        var cleaned = new string([.. name.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '-')]).Trim('-', '.');
        return cleaned.Length == 0 ? "raport" : cleaned.Length > 100 ? cleaned[..100] : cleaned;
    }
}

/// <summary>CSV in UTF-8 cu BOM (il deschide corect Excel), separator „;” (virgula e zecimala in format romanesc), ghilimele dublate, rand nou CRLF.</summary>
public static class ReportCsv
{
    public static byte[] Write(ReportTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var text = new StringBuilder();
        text.Append(string.Join(';', table.Columns.Select(c => Cell(c.Header)))).Append("\r\n");
        foreach (var row in table.Rows)
        {
            text.Append(string.Join(';', row.Select(Cell))).Append("\r\n");
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())];
    }

    /// <summary>
    /// O celula care incepe cu „=”, „+”, „@”, tab sau CR (sau cu „-” urmat de altceva decat cifra) ar fi evaluata ca formula de Excel (injectie CSV): se prefixeaza cu apostrof.
    /// Numerele negative („-12.5”) raman neschimbate.
    /// </summary>
    public static string Cell(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Length > 0 && (text[0] is '=' or '+' or '@' or '\t' or '\r' || (text[0] == '-' && !(text.Length > 1 && (char.IsDigit(text[1]) || text[1] is '.' or ',')))))
        {
            text = "'" + text;
        }

        return text.IndexOfAny([';', '"', '\r', '\n']) >= 0 ? $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : text;
    }
}

/// <summary>PDF-ul unui raport: antetul firmei, titlul si filtrele, tabelul (A4 pe lat cand are multe coloane) si numarul paginii.</summary>
public static class ReportPdf
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Bucharest");

    public static byte[] Render(CompanySnapshotDto company, ReportTable table, DateTimeOffset generatedAt)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(table);
        var local = TimeZoneInfo.ConvertTime(generatedAt, Zone);
        var weights = table.Columns.Select(c => c.Numeric ? 1f : 2f).ToList();
        return Document.Create(document => document.Page(page =>
        {
            page.Size(table.Columns.Count > 6 ? PageSizes.A4.Landscape() : PageSizes.A4);
            page.Margin(30);
            page.DefaultTextStyle(t => t.FontSize(9));
            page.Header().Column(c =>
            {
                c.Item().Text(company.Name).Bold().FontSize(12);
                c.Item().Text($"CUI {company.FiscalCode} · {company.TradeRegisterNo} · {company.Address}, {company.City}");
                c.Item().PaddingTop(10).Text(table.Title).Bold().FontSize(13);
                foreach (var filter in table.Filters ?? [])
                {
                    c.Item().Text(filter).FontColor(Colors.Grey.Darken2);
                }
            });
            page.Content().PaddingTop(10).Table(grid =>
            {
                grid.ColumnsDefinition(cols =>
                {
                    foreach (var weight in weights)
                    {
                        cols.RelativeColumn(weight);
                    }
                });
                grid.Header(h =>
                {
                    foreach (var column in table.Columns)
                    {
                        var cell = h.Cell().BorderBottom(1).Padding(2);
                        (column.Numeric ? cell.AlignRight() : cell).Text(column.Header).Bold();
                    }
                });
                foreach (var row in table.Rows)
                {
                    for (var i = 0; i < table.Columns.Count; i++)
                    {
                        var cell = grid.Cell().BorderBottom(0.25f).BorderColor(Colors.Grey.Lighten2).Padding(2);
                        (table.Columns[i].Numeric ? cell.AlignRight() : cell).Text(i < row.Count ? row[i] ?? string.Empty : string.Empty);
                    }
                }
            });
            page.Footer().Row(r =>
            {
                r.RelativeItem().Text($"Generat la {local:dd.MM.yyyy HH:mm}").FontColor(Colors.Grey.Darken1);
                r.RelativeItem().AlignRight().Text(t =>
                {
                    t.Span("Pagina ");
                    t.CurrentPageNumber();
                    t.Span(" din ");
                    t.TotalPages();
                });
            });
        })).GeneratePdf();
    }
}
