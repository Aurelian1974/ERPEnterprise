using System.Globalization;
using ClosedXML.Excel;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Operations;

namespace Erp.FixedAssets.Infrastructure.Operations;

/// <summary>
/// Raportul evaluatorului din Excel (02.15 M4.5, decizia D5): prima foaie, coloanele A-D ca in CSV (NrInventar, ValoareJusta, DurataRamasa, Nota), de la
/// randul 1. Numarul de inventar se ia cu formatul celulei (zerourile din fata raman); sumele si lunile numerice cu punct zecimal, ca sa nu depinda de
/// limba calculatorului.
/// </summary>
internal sealed class RevaluationSpreadsheet : IRevaluationSpreadsheet
{
    private const int Columns = 4;

    private const int MaxRows = 10_000;

    public IReadOnlyList<IReadOnlyList<string>>? Read(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (ArchiveLimits.ExpandsBeyond(content, ArchiveLimits.MaxWorkbookBytes))
        {
            return null;
        }

        XLWorkbook workbook;
        try
        {
            workbook = new XLWorkbook(new MemoryStream(content, writable: false));
        }
        catch (Exception e) when (e is InvalidDataException or IOException or FormatException or InvalidOperationException or ArgumentException
            or System.Xml.XmlException)
        {
            return null;
        }

        using (workbook)
        {
            var sheet = workbook.Worksheets.FirstOrDefault();
            var last = sheet?.LastRowUsed()?.RowNumber() ?? 0;
            if (sheet is null || last > MaxRows)
            {
                return sheet is null ? [] : null;
            }

            var rows = new List<IReadOnlyList<string>>(last);
            for (var r = 1; r <= last; r++)
            {
                rows.Add([.. Enumerable.Range(1, Columns).Select(c => Text(sheet.Cell(r, c), c == 1))]);
            }

            return rows;
        }
    }

    private static string Text(IXLCell cell, bool formatted) =>
        cell.DataType == XLDataType.Number && !formatted
            ? cell.GetValue<decimal>().ToString(CultureInfo.InvariantCulture)
            : cell.DataType == XLDataType.Number ? cell.GetFormattedString() : cell.GetString();
}
