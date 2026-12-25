using System.Globalization;
using ClosedXML.Excel;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Quotations;

namespace Erp.Purchasing.Infrastructure.Quotations;

/// <summary>
/// Excelul de raspuns la cererea de oferta (02.04 A2 3.4, 4.4): foaia vizibila cu antetul de completat (B6:B16) si liniile cererii (de la randul 19, coloana A =
/// identificatorul liniei), foaia „_erp” foarte ascunsa cu identificatorul semnat al cererii si al furnizorului (A1).
/// </summary>
public sealed class RfqResponseWorkbook : IRfqResponseFile
{
    private const string Hidden = "_erp";
    private const int HeaderRow = 18;
    private const int FirstLine = 19;

    private static readonly string[] HeaderLabelsRo =
        ["Referința ofertei", "Data ofertei", "Valabilă până la", "Moneda", "Termen de plată (zile)", "Termen de livrare (zile)", "Incoterm", "Loc Incoterm",
         "Transport facturat separat", "Valoare minimă de comandă", "Observații"];

    private static readonly string[] HeaderLabelsEn =
        ["Quotation reference", "Quotation date", "Valid until", "Currency", "Payment term (days)", "Lead time (days)", "Incoterm", "Incoterm place",
         "Freight charged separately", "Minimum order value", "Notes"];

    private static readonly string[] ColumnsRo =
        ["ID", "Nr.", "Cod", "Cod furnizor", "Denumire", "UM", "Cantitate", "Data necesară", "Specificație", "Preț unitar", "Reducere %", "Cantitate minimă",
         "Termen livrare (zile)", "Observații", "Alternativă propusă"];

    private static readonly string[] ColumnsEn =
        ["ID", "No.", "Code", "Supplier code", "Description", "UoM", "Quantity", "Needed by", "Specification", "Unit price", "Discount %", "Minimum quantity",
         "Lead time (days)", "Notes", "Proposed alternative"];

    public byte[] Write(RfqResponseSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        var en = sheet.Language == "en";
        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add(en ? "Quotation" : "Oferta");
        ws.Cell(1, 1).Value = (en ? "Request for quotation " : "Cerere de ofertă ") + sheet.RfqNumber;
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;
        ws.Cell(2, 1).Value = en ? "Buyer" : "Cumpărător";
        ws.Cell(2, 2).Value = sheet.CompanyName;
        ws.Cell(3, 1).Value = en ? "Supplier" : "Furnizor";
        ws.Cell(3, 2).Value = sheet.SupplierName;
        ws.Cell(4, 1).Value = en ? "Reply by" : "Termen de răspuns";
        ws.Cell(4, 2).Value = sheet.ResponseDueAt.ToDateTime(TimeOnly.MinValue);
        ws.Cell(4, 2).Style.DateFormat.Format = "dd.MM.yyyy";

        var labels = en ? HeaderLabelsEn : HeaderLabelsRo;
        for (var i = 0; i < labels.Length; i++)
        {
            ws.Cell(6 + i, 1).Value = labels[i];
            ws.Cell(6 + i, 2).Style.Fill.BackgroundColor = XLColor.LightYellow;
        }

        ws.Cell(9, 2).Value = sheet.CurrencyCode ?? "RON";
        ws.Cell(7, 2).Style.DateFormat.Format = "dd.MM.yyyy";
        ws.Cell(8, 2).Style.DateFormat.Format = "dd.MM.yyyy";

        var columns = en ? ColumnsEn : ColumnsRo;
        for (var c = 0; c < columns.Length; c++)
        {
            var cell = ws.Cell(HeaderRow, c + 1);
            cell.Value = columns[c];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.LightGray;
        }

        var row = FirstLine;
        foreach (var line in sheet.Lines)
        {
            ws.Cell(row, 1).Value = line.RfqLineId;
            ws.Cell(row, 2).Value = line.LineNumber;
            ws.Cell(row, 3).Value = line.VariantCode;
            ws.Cell(row, 4).Value = line.SupplierCode;
            ws.Cell(row, 5).Value = line.Name;
            ws.Cell(row, 6).Value = line.UomCode;
            ws.Cell(row, 7).Value = line.Qty;
            if (line.NeededBy is { } needed)
            {
                ws.Cell(row, 8).Value = needed.ToDateTime(TimeOnly.MinValue);
                ws.Cell(row, 8).Style.DateFormat.Format = "dd.MM.yyyy";
            }

            ws.Cell(row, 9).Value = line.Specification;
            ws.Range(row, 10, row, 15).Style.Fill.BackgroundColor = XLColor.LightYellow;
            row++;
        }

        ws.Column(1).Hide();
        ws.Columns(2, 15).AdjustToContents(HeaderRow, Math.Max(row - 1, HeaderRow));
        ws.Column(1).Width = 10;

        var hidden = workbook.Worksheets.Add(Hidden);
        hidden.Cell(1, 1).Value = sheet.Token;
        hidden.Visibility = XLWorksheetVisibility.VeryHidden;

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    public RfqResponseContent Read(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (ArchiveLimits.ExpandsBeyond(content, ArchiveLimits.MaxWorkbookBytes))
        {
            throw Invalid("Fișierul Excel dezarhivat depășește 200 MB.");
        }

        XLWorkbook workbook;
        try
        {
            workbook = new XLWorkbook(new MemoryStream(content, writable: false));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw Invalid("Fișierul nu este un Excel (.xlsx) valid.");
        }

        using (workbook)
        {
            if (!workbook.TryGetWorksheet(Hidden, out var hidden) || workbook.Worksheets.Count < 2)
            {
                throw Invalid("Fișierul nu este Excelul de răspuns al unei cereri de ofertă.");
            }

            var token = hidden.Cell(1, 1).GetString();
            var ws = workbook.Worksheets.First(w => w.Name != Hidden);
            var rows = new List<RfqResponseRow>();
            var last = ws.LastRowUsed()?.RowNumber() ?? 0;
            for (var r = FirstLine; r <= last; r++)
            {
                var id = Number(ws.Cell(r, 1));
                if (id is null)
                {
                    continue;
                }

                rows.Add(new RfqResponseRow(r, (long)id.Value, Number(ws.Cell(r, 10)), Number(ws.Cell(r, 11)), Number(ws.Cell(r, 12)), Short(ws.Cell(r, 13)), Text(ws.Cell(r, 14)),
                    Text(ws.Cell(r, 15))));
            }

            return new RfqResponseContent(string.IsNullOrWhiteSpace(token) ? null : token, Text(ws.Cell(6, 2)), DateValue(ws.Cell(7, 2)), DateValue(ws.Cell(8, 2)),
                Text(ws.Cell(9, 2))?.ToUpperInvariant(), Short(ws.Cell(10, 2)), Short(ws.Cell(11, 2)), Text(ws.Cell(12, 2))?.ToUpperInvariant(), Text(ws.Cell(13, 2)),
                Number(ws.Cell(14, 2)), Number(ws.Cell(15, 2)), Text(ws.Cell(16, 2)), rows);
        }
    }

    private static ErpValidationException Invalid(string message) =>
        new(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["file"] = [message] });

    private static string? Text(IXLCell cell)
    {
        var value = cell.GetString().Trim();
        return value.Length == 0 ? null : value;
    }

    private static decimal? Number(IXLCell cell)
    {
        if (cell.IsEmpty())
        {
            return null;
        }

        if (cell.DataType == XLDataType.Number)
        {
            return (decimal)cell.GetDouble();
        }

        var text = cell.GetString().Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
        return decimal.TryParse(text, NumberStyles.Number, CultureInfo.GetCultureInfo("ro-RO"), out var ro) ? ro
            : decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var inv) ? inv
            : throw Invalid($"Celula {cell.Address} nu conține un număr.");
    }

    private static short? Short(IXLCell cell) => Number(cell) is { } n ? (short)Indicator.Round(n, 0) : null;

    private static DateOnly? DateValue(IXLCell cell)
    {
        if (cell.IsEmpty())
        {
            return null;
        }

        if (cell.DataType == XLDataType.DateTime)
        {
            return DateOnly.FromDateTime(cell.GetDateTime());
        }

        var text = cell.GetString().Trim();
        return DateOnly.TryParseExact(text, ["dd.MM.yyyy", "yyyy-MM-dd", "d.M.yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date
            : throw Invalid($"Celula {cell.Address} nu conține o dată (zz.ll.aaaa).");
    }
}
