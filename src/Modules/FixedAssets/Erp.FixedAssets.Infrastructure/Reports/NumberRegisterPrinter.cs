using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Reports;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Erp.FixedAssets.Infrastructure.Reports;

/// <summary>
/// Registrul numerelor de inventar tiparit (formularul Cod 14-2-1 din anexele OMFP 2634/2015; 02.15 M7 3.5; plan 5.1, sesiunea 6 E7; macheta m7-06):
/// entitatea si numarul paginii in antet, coloanele formularului (1 numarul de inventar, 2 codul de clasificare, 3 denumirea si caracteristicile
/// tehnice, 4 locul unde se afla, 5 alte mentiuni), numerele in ordine, cu antetul tabelului repetat pe fiecare pagina.
/// </summary>
public sealed class NumberRegisterPrinter : INumberRegisterPrinter
{
    private static readonly string[] Heads =
        ["Nr. de inventar", "Codul de clasificare", "Denumirea mijlocului fix și caracteristici tehnice", "Locul unde se află", "Alte mențiuni"];

    public byte[] Print(IReadOnlyList<NumberRegisterFormLine> lines, CompanySnapshotDto company)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(company);

        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(30);
            page.DefaultTextStyle(t => t.FontSize(8));
            page.Header().Column(h =>
            {
                h.Item().AlignRight().Text("Cod 14-2-1");
                h.Item().Row(row =>
                {
                    row.RelativeItem().Text($"Entitatea {company.Name} · CUI {company.FiscalCode}").Bold();
                    row.ConstantItem(120).AlignRight().Text(t => { t.Span("Nr. pagină "); t.CurrentPageNumber(); });
                });
                h.Item().PaddingTop(6).AlignCenter().Text("REGISTRUL NUMERELOR DE INVENTAR").Bold().FontSize(12);
            });
            page.Content().PaddingTop(8).Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.RelativeColumn(2);
                    cols.RelativeColumn(2);
                    cols.RelativeColumn(5);
                    cols.RelativeColumn(3);
                    cols.RelativeColumn(4);
                });
                table.Header(header =>
                {
                    foreach (var head in Heads)
                    {
                        header.Cell().Border(0.5f).Background(Colors.Grey.Lighten3).Padding(2).Text(head).Bold().FontSize(7);
                    }

                    for (var i = 1; i <= Heads.Length; i++)
                    {
                        header.Cell().Border(0.5f).Padding(1).AlignCenter().Text(i.ToString(System.Globalization.CultureInfo.InvariantCulture)).FontSize(6);
                    }
                });

                foreach (var line in lines)
                {
                    Cell(table, line.InventoryNumber);
                    Cell(table, line.ClassificationCode ?? "—");
                    Cell(table, line.Description);
                    Cell(table, line.LocationName ?? "—");
                    Cell(table, line.Remarks);
                }

                if (lines.Count == 0)
                {
                    table.Cell().ColumnSpan(5).Border(0.5f).Padding(2).Text("Nu există numere alocate.");
                }
            });
        })).GeneratePdf();
    }

    private static void Cell(TableDescriptor table, string text) => table.Cell().Border(0.5f).Padding(2).Text(text);
}
