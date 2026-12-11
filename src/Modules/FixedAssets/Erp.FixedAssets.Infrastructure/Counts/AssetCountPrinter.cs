using System.Globalization;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Counts;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Erp.FixedAssets.Infrastructure.Counts;

/// <summary>
/// Listele de inventariere (02.15 M7 3.4, decizia 7; pasul M7.1) dupa formularul „Lista de inventariere” Cod 14-3-12/b din OMFP 2634/2015, cu QuestPDF:
/// cate o lista pe locatie (gestiune) si fel, separat bunurile firmei (mijloace fixe, obiecte de inventar) si cele ale tertilor (cu proprietarul si actul
/// de predare, cum cere formularul); coloanele denumire, cod, U/M, cantitatea scriptica si faptica, valoarea contabila, valoarea de inventar si
/// deprecierea; semnaturile comisiei locatiei (sau ale comisiei centrale) si ale gestionarului.
/// </summary>
public sealed class AssetCountPrinter : IAssetCountPrinter
{
    private static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");

    private static readonly string[] Kinds = ["", "Mijloace fixe", "Obiecte de inventar în folosință", "Bunuri aparținând altor entități"];

    public byte[] PrintLists(AssetCountDto count, IReadOnlyList<AssetCountLineDto> lines, CompanySnapshotDto company)
    {
        ArgumentNullException.ThrowIfNull(count);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(company);

        var lists = lines.GroupBy(l => (l.ExpectedLocationId, l.ExpectedLocationName, l.LineKind))
            .OrderBy(g => g.Key.ExpectedLocationName is null ? 1 : 0).ThenBy(g => g.Key.ExpectedLocationName, StringComparer.CurrentCulture)
            .ThenBy(g => g.Key.LineKind).ToList();
        return Document.Create(document =>
        {
            if (lists.Count == 0)
            {
                document.Page(page =>
                {
                    page.Size(PageSizes.A4.Landscape());
                    page.Margin(30);
                    page.Content().Text($"Inventarul {count.Number} nu are linii (instantaneul se ia la pornire).");
                });
            }

            foreach (var list in lists)
            {
                document.Page(page => Page(page, count, company, list.Key.ExpectedLocationId, list.Key.ExpectedLocationName, list.Key.LineKind, [.. list]));
            }
        }).GeneratePdf();
    }

    private static void Page(PageDescriptor page, AssetCountDto count, CompanySnapshotDto company, int? locationId, string? locationName, byte kind,
        IReadOnlyList<AssetCountLineDto> lines)
    {
        var thirdParty = kind == AssetCountLineKinds.ThirdParty;
        page.Size(PageSizes.A4.Landscape());
        page.Margin(30);
        page.DefaultTextStyle(t => t.FontSize(8));
        page.Header().Column(c =>
        {
            c.Item().Row(r =>
            {
                r.RelativeItem().Text($"Entitatea: {company.Name} · CUI {company.FiscalCode}").Bold();
                r.RelativeItem().AlignRight().Text($"Gestiunea / locul: {locationName ?? "fără locație"}");
            });
            c.Item().PaddingTop(8).AlignCenter().Text("LISTĂ DE INVENTARIERE").Bold().FontSize(12);
            c.Item().AlignCenter().Text($"{Kinds[kind]} · data {Day(count.CountDate)} · inventarul {count.Number} ({count.TransactionCode})");
            c.Item().AlignRight().Text("Cod 14-3-12/b").FontSize(7);
        });
        page.Content().PaddingTop(8).Column(c =>
        {
            c.Spacing(8);
            c.Item().Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.ConstantColumn(24);
                    cols.RelativeColumn(5);
                    cols.RelativeColumn(2);
                    cols.ConstantColumn(30);
                    cols.RelativeColumn(1.4f);
                    cols.RelativeColumn(1.4f);
                    cols.RelativeColumn(2);
                    cols.RelativeColumn(2);
                    cols.RelativeColumn(thirdParty ? 4 : 2);
                });
                var heads = new[]
                {
                    "Nr. crt.", "Denumirea bunurilor inventariate", "Cod / nr. inventar", "U/M", "Cantitate scriptică", "Cantitate faptică",
                    thirdParty ? "Valoare declarată" : "Valoarea contabilă", "Valoarea de inventar",
                    thirdParty ? "Proprietar · act de predare (nr., data)" : "Depreciere (valoare · motiv)",
                };
                foreach (var head in heads)
                {
                    table.Cell().Border(0.5f).Background(Colors.Grey.Lighten3).Padding(2).Text(head).Bold().FontSize(7);
                }

                var i = 0;
                foreach (var line in lines)
                {
                    var name = line.Name + (line.CheckMode == 2 ? " (verificare documentară)" : string.Empty) + (line.IsConserved ? " (în conservare)" : string.Empty)
                        + (line.ExpectedEmployeeName is null ? string.Empty : $" · {line.ExpectedEmployeeName}");
                    Cell(table, (++i).ToString(CultureInfo.InvariantCulture));
                    Cell(table, name);
                    Cell(table, line.LabelCode);
                    Cell(table, line.UomCode);
                    Cell(table, line.ExpectedQuantity.ToString("0.######", Romanian), right: true);
                    Cell(table, line.FoundQuantity?.ToString("0.######", Romanian) ?? string.Empty, right: true);
                    Cell(table, line.BookValue.ToString("N2", Romanian), right: true);
                    Cell(table, string.Empty, right: true);
                    Cell(table, thirdParty
                        ? $"{line.OwnerName} · {line.ContractNumber ?? "—"}{(line.ContractStart is { } start ? $", {Day(start)}" : string.Empty)}"
                        : string.Empty);
                }
            });
            c.Item().AlignRight().Text($"Total valoare: {lines.Sum(l => l.BookValue).ToString("N2", Romanian)} lei").Bold();
            var committee = count.Committees.FirstOrDefault(m => locationId is not null && m.Locations.Any(l => l.Id == locationId))
                ?? count.Committees.FirstOrDefault(m => m.IsCentral);
            c.Item().PaddingTop(12).Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.RelativeColumn(2);
                    cols.RelativeColumn(4);
                    cols.RelativeColumn(3);
                });
                foreach (var head in new[] { "Comisia de inventariere", "Numele și prenumele", "Semnătura" })
                {
                    table.Cell().Border(0.5f).Background(Colors.Grey.Lighten3).Padding(2).Text(head).Bold().FontSize(7);
                }

                foreach (var member in committee?.Members ?? [])
                {
                    Cell(table, member.IsChair ? "Președinte" : "Membru");
                    Cell(table, member.EmployeeName);
                    Cell(table, string.Empty);
                }

                Cell(table, "Gestionar / responsabil");
                Cell(table, string.Empty);
                Cell(table, string.Empty);
            });
        });
        page.Footer().AlignRight().Text(t => { t.Span("Pagina "); t.CurrentPageNumber(); t.Span(" din "); t.TotalPages(); });
    }

    private static void Cell(TableDescriptor table, string text, bool right = false)
    {
        var cell = table.Cell().Border(0.5f).Padding(2);
        (right ? cell.AlignRight() : cell).Text(text);
    }

    private static string Day(DateOnly d) => d.ToString("dd.MM.yyyy", Romanian);
}
