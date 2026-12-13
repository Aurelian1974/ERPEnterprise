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

    public byte[] PrintLists(AssetCountData count, IReadOnlyList<AssetCountLineData> lines, CompanySnapshotDto company)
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

    private static void Page(PageDescriptor page, AssetCountData count, CompanySnapshotDto company, int? locationId, string? locationName, byte kind,
        IReadOnlyList<AssetCountLineData> lines)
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
            if (kind == AssetCountLineKinds.Asset)
            {
                c.Item().AlignCenter().Text($"Valoarea contabilă la {Day(AssetCountValuation.ValueDate(count.CountDate))}").FontSize(8);
            }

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
                    Cell(table, AssetCountValuation.InventoryValue(line)?.ToString("N2", Romanian) ?? string.Empty, right: true);
                    Cell(table, thirdParty
                        ? $"{line.OwnerName} · {line.ContractNumber ?? "—"}{(line.ContractStart is { } start ? $", {Day(start)}" : string.Empty)}"
                        : AssetCountValuation.Impairment(line) is { } impairment
                            ? $"{impairment.Amount.ToString("N2", Romanian)}{(impairment.Reason is null ? string.Empty : $" · {impairment.Reason}")}"
                            : string.Empty);
                    // Componentele bunului principal (sesiunea 5, T4): informativ, sub linie, fara cantitati proprii.
                    foreach (var component in line.Components ?? [])
                    {
                        Cell(table, string.Empty);
                        Cell(table, $"   componentă a {line.LabelCode}: {component.Name}");
                        Cell(table, component.InventoryNumber ?? "—");
                        Cell(table, line.UomCode);
                        Cell(table, string.Empty);
                        Cell(table, string.Empty);
                        Cell(table, component.BookValue.ToString("N2", Romanian), right: true);
                        Cell(table, AssetCountValuation.ComponentInventoryValue(line, component)?.ToString("N2", Romanian) ?? string.Empty, right: true);
                        Cell(table, string.Empty);
                    }
                }
            });
            c.Item().AlignRight().Text($"Total valoare: {lines.Sum(AssetCountValuation.BookValueWithComponents).ToString("N2", Romanian)} lei").Bold();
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

    private static readonly string[] DifferenceNames = ["", "Lipsă", "Plus de cantitate", "Găsit în alt loc", "Stare", "Extra", "Verificare documentară"];

    private static readonly string[] ResolutionNames = ["", "Lipsă imputată", "Lipsă neimputabilă", "Plus", "Mutare", "Depreciere", "Casare",
        "Conservare", "Fără acțiune", "Eroare de scanare", "Ieșit ulterior", "Confirmat documentar"];

    /// <summary>
    /// Procesul-verbal de inventariere (02.15 M7 3.4; pasul M7.3): antetul cu decizia si perimetrul, comisiile cu membrii, rezultatele pe locatii
    /// (linii, constatate, valoarea contabila), diferentele cu rezolvarea si documentul generat (numarul sau „ciornă”), totalurile si semnaturile
    /// comisiei centrale.
    /// </summary>
    public byte[] PrintReport(AssetCountData count, IReadOnlyList<AssetCountDifferenceData> differences, CompanySnapshotDto company)
    {
        ArgumentNullException.ThrowIfNull(count);
        ArgumentNullException.ThrowIfNull(differences);
        ArgumentNullException.ThrowIfNull(company);

        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(30);
            page.DefaultTextStyle(t => t.FontSize(8));
            page.Header().Column(c =>
            {
                c.Item().Text($"Entitatea: {company.Name} · CUI {company.FiscalCode}").Bold();
                c.Item().PaddingTop(8).AlignCenter().Text("PROCES-VERBAL DE INVENTARIERE").Bold().FontSize(12);
                c.Item().AlignCenter().Text($"Inventarul {count.Number} ({count.TransactionCode}) · data inventarului {Day(count.CountDate)}");
            });
            page.Content().PaddingTop(8).Column(c =>
            {
                c.Spacing(6);
                var scope = string.Join(", ", new[] { count.IncludeAssets ? "mijloace fixe" : null, count.IncludeInUse ? "obiecte de inventar în folosință" : null,
                    count.IncludeThirdParty ? "bunuri ale terților" : null }.Where(x => x is not null));
                c.Item().Text($"Decizia: {count.DecisionReference ?? "—"} · perimetrul: {(count.Locations.Count == 0 ? "toate locațiile" : string.Join(", ", count.Locations.Select(l => l.Name)))} · {scope}.");
                foreach (var committee in count.Committees)
                {
                    c.Item().Text($"{committee.Name}{(committee.IsCentral ? " (centrală)" : string.Empty)}: "
                        + string.Join(", ", committee.Members.Select(m => m.EmployeeName + (m.IsChair ? " (președinte)" : string.Empty)))
                        + (committee.Locations.Count == 0 ? string.Empty : $" · locații: {string.Join(", ", committee.Locations.Select(l => l.Name))}"));
                }

                c.Item().PaddingTop(4).Text("Rezultatele pe locații").Bold();
                c.Item().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.RelativeColumn(4);
                        cols.RelativeColumn(1);
                        cols.RelativeColumn(1);
                        cols.RelativeColumn(2);
                    });
                    foreach (var head in new[] { "Locația", "Linii", "Constatate", "Valoarea contabilă" })
                    {
                        table.Cell().Border(0.5f).Background(Colors.Grey.Lighten3).Padding(2).Text(head).Bold().FontSize(7);
                    }

                    foreach (var p in count.Progress)
                    {
                        Cell(table, p.LocationName ?? "fără locație");
                        Cell(table, p.Lines.ToString(CultureInfo.InvariantCulture), right: true);
                        Cell(table, p.Checked.ToString(CultureInfo.InvariantCulture), right: true);
                        Cell(table, p.BookValue.ToString("N2", Romanian), right: true);
                    }
                });

                c.Item().PaddingTop(4).Text($"Diferențele constatate ({differences.Count})").Bold();
                c.Item().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.RelativeColumn(1.4f);
                        cols.RelativeColumn(4);
                        cols.RelativeColumn(1);
                        cols.RelativeColumn(1.6f);
                        cols.RelativeColumn(3);
                        cols.RelativeColumn(1.6f);
                    });
                    foreach (var head in new[] { "Diferența", "Bunul · unde", "Cantitate", "Valoarea contabilă", "Rezolvarea", "Documentul" })
                    {
                        table.Cell().Border(0.5f).Background(Colors.Grey.Lighten3).Padding(2).Text(head).Bold().FontSize(7);
                    }

                    foreach (var d in differences)
                    {
                        var where = d.DifferenceKind == 3
                            ? $"era {d.ExpectedLocationName ?? "—"} → {d.FoundLocationName ?? "—"}"
                            : d.ExpectedLocationName ?? d.FoundLocationName ?? "—";
                        var resolution = d.ResolutionKind is { } k ? ResolutionNames[k] : "fără rezolvare";
                        if (d.ChargeEmployeeName is not null)
                        {
                            resolution += $" · {d.ChargeEmployeeName} {d.ChargeAmount?.ToString("N2", Romanian)}";
                        }

                        if (d.FairValue is { } fair)
                        {
                            resolution += $" · valoare justă {fair.ToString("N2", Romanian)}";
                        }

                        if (d.Reason is not null)
                        {
                            resolution += $" · {d.Reason}";
                        }

                        Cell(table, DifferenceNames[d.DifferenceKind]);
                        Cell(table, $"{d.LabelCode} {d.Name} · {where}");
                        Cell(table, d.Quantity.ToString("0.######", Romanian), right: true);
                        Cell(table, d.BookValue?.ToString("N2", Romanian) ?? "—", right: true);
                        Cell(table, resolution);
                        Cell(table, d.DocumentId is null ? "—" : d.DocumentNumber ?? "ciornă");
                    }
                });

                var central = count.Committees.FirstOrDefault(m => m.IsCentral) ?? count.Committees.FirstOrDefault();
                c.Item().PaddingTop(12).Text("Comisia de inventariere").Bold();
                foreach (var member in central?.Members ?? [])
                {
                    c.Item().Text($"{(member.IsChair ? "Președinte" : "Membru")}: {member.EmployeeName} ............................................");
                }
            });
            page.Footer().AlignRight().Text(t => { t.Span("Pagina "); t.CurrentPageNumber(); t.Span(" din "); t.TotalPages(); });
        })).GeneratePdf();
    }

    private static void Cell(TableDescriptor table, string text, bool right = false)
    {
        var cell = table.Cell().Border(0.5f).Padding(2);
        (right ? cell.AlignRight() : cell).Text(text);
    }

    private static string Day(DateOnly d) => d.ToString("dd.MM.yyyy", Romanian);
}
