using System.Globalization;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Reports;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Erp.FixedAssets.Infrastructure.Reports;

/// <summary>
/// Fisa mijlocului fix (formularul Cod 14-2-2 din OMFP 2634/2015; 02.15 M7 3.5; pasul M7.4; macheta m7-04), cu QuestPDF: identificarea (numarul de
/// inventar, denumirea cu componentele, codul de clasificare, grupa si contul, documentul de intrare si furnizorul, PIF, valoarea de intrare, durata,
/// metoda, locul si responsabilul, caracteristicile) si operatiile pe regim (data, documentul, felul operatiei, valoarea, amortizarea, valoarea ramasa).
/// </summary>
public sealed class AssetSheetPrinter : IAssetSheetPrinter
{
    private static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");

    private static readonly string[] Methods = ["", "liniar", "degresiv", "accelerat", "pe unități de producție", "fără amortizare"];

    private static readonly Dictionary<string, string> Books = new(StringComparer.Ordinal) { ["BOOK"] = "contabil", ["TAX"] = "fiscal", ["IFRS"] = "IFRS" };

    public byte[] Print(AssetSheetHeader header, IReadOnlyList<AssetSheetComponent> components, IReadOnlyList<AssetSheetLine> lines, CompanySnapshotDto company,
        string bookCode)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(components);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(company);

        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(30);
            page.DefaultTextStyle(t => t.FontSize(8));
            page.Header().Row(row =>
            {
                row.RelativeItem().Text($"{company.Name} · CUI {company.FiscalCode} · {company.TradeRegisterNo}").Bold();
                row.ConstantItem(120).AlignRight().Text("Cod 14-2-2");
            });
            page.Content().PaddingTop(10).Column(c =>
            {
                c.Spacing(4);
                c.Item().AlignCenter().Text($"FIȘA MIJLOCULUI FIX nr. de inventar {header.InventoryNumber}").Bold().FontSize(12);
                c.Item().AlignCenter().Text($"regimul {Books.GetValueOrDefault(bookCode, bookCode)}");
                var name = components.Count == 0 ? header.Name
                    : $"{header.Name}, cu componentele {string.Join(", ", components.Select(x => $"{x.InventoryNumber} ({x.Name})"))}";
                c.Item().PaddingTop(6).Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.RelativeColumn(2);
                        cols.RelativeColumn(4);
                        cols.RelativeColumn(2);
                        cols.RelativeColumn(4);
                    });
                    Field(table, "Denumire", name, wide: true);
                    Field(table, "Cod de clasificare", header.ClassificationCode is null ? "—" : $"{header.ClassificationCode} {header.ClassificationName}".Trim());
                    Field(table, "Grupa / contul", $"{header.AssetGroupCode} · {header.AssetAccountCode}");
                    Field(table, "Document de intrare", header.IntakeNumber is null ? "—"
                        : $"{header.IntakeNumber} din {Day(header.IntakeAccountingDate ?? header.IntakeDate)}{(header.IntakeSourceRef is null ? string.Empty : $" · {header.IntakeSourceRef}")}");
                    Field(table, "Furnizor", header.SupplierName ?? "—");
                    Field(table, "Data punerii în funcțiune", header.CommissioningDate is { } pif
                        ? $"{Day(pif)}{(header.CommissioningNumber is null ? string.Empty : $" · {header.CommissioningNumber}")}" : "—");
                    Field(table, "Valoare de intrare", $"{Money(header.IntakeValue)} lei");
                    Field(table, "Durata normală de funcționare", header.UsefulLifeMonths is { } months
                        ? $"{months} luni{(months % 12 == 0 && months > 0 ? $" ({months / 12} ani)" : string.Empty)}" : "—");
                    Field(table, "Metoda de amortizare", header.DepreciationMethod is { } m && m < Methods.Length
                        ? $"{Methods[m]}{(header.DepreciationProfileName is null ? string.Empty : $" ({header.DepreciationProfileName})")}" : "—");
                    Field(table, "Locul de folosință", header.LocationName ?? "—");
                    Field(table, "Responsabil", header.ResponsibleName ?? "—");
                    var traits = string.Join(" · ", new[] { header.SerialNumber is null ? null : $"serie {header.SerialNumber}",
                        header.ManufactureYear is { } y ? $"an fabricație {y}" : null }.Where(x => x is not null));
                    Field(table, "Caracteristici", traits.Length == 0 ? "—" : traits, wide: true);
                    if (header.DisposalDate is { } disposal)
                    {
                        Field(table, "Data ieșirii", Day(disposal), wide: true);
                    }
                });

                c.Item().PaddingTop(8).Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.RelativeColumn(2);
                        cols.RelativeColumn(3);
                        cols.RelativeColumn(5);
                        cols.RelativeColumn(2);
                        cols.RelativeColumn(2);
                        cols.RelativeColumn(2);
                    });
                    foreach (var head in new[] { "Data", "Documentul", "Felul operației", "Valoare", "Amortizare", "Valoare rămasă" })
                    {
                        table.Cell().Border(0.5f).Background(Colors.Grey.Lighten3).Padding(2).Text(head).Bold().FontSize(7);
                    }

                    foreach (var line in lines)
                    {
                        Cell(table, Day(line.Date));
                        Cell(table, line.Document ?? "—");
                        Cell(table, line.Operation);
                        Cell(table, line.Gross == 0m ? "—" : Money(line.Gross), right: true);
                        Cell(table, line.Depreciation == 0m ? "—" : Money(line.Depreciation), right: true);
                        Cell(table, Money(line.Remaining), right: true);
                    }
                });

                c.Item().PaddingTop(24).Row(row =>
                {
                    row.RelativeItem().Text("Întocmit:");
                    row.RelativeItem().Text("Verificat:");
                });
            });
            page.Footer().AlignRight().Text(t => { t.Span("Pagina "); t.CurrentPageNumber(); t.Span(" din "); t.TotalPages(); });
        })).GeneratePdf();
    }

    private static void Field(TableDescriptor table, string label, string value, bool wide = false)
    {
        table.Cell().Border(0.5f).Background(Colors.Grey.Lighten4).Padding(2).Text(label).FontSize(7);
        table.Cell().ColumnSpan(wide ? 3u : 1u).Border(0.5f).Padding(2).Text(value);
    }

    private static void Cell(TableDescriptor table, string text, bool right = false)
    {
        var cell = table.Cell().Border(0.5f).Padding(2);
        (right ? cell.AlignRight() : cell).Text(text);
    }

    private static string Money(decimal value) => value.ToString("#,##0.00", Romanian);

    private static string Day(DateOnly d) => d.ToString("dd.MM.yyyy", Romanian);
}
