using System.Globalization;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.InUse;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Erp.FixedAssets.Infrastructure.InUse;

/// <summary>
/// Fisa de evidenta a obiectelor de inventar in folosinta (OMFP 2634/2015; 02.15 M6 3.4, pasul M6.5), cu QuestPDF: firma, persoana sau locatia,
/// data; pozitiile la data (nr. crt., denumirea, numarul individual, U/M, cantitatea, valoarea unitara si totala, data darii, documentul), miscarile
/// din perioada, optional mijloacele fixe ale persoanei, ultima confirmare a primirii si semnaturile (predat, primit).
/// </summary>
public sealed class InUseSheetPrinter : IInUseSheetPrinter
{
    private static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");

    private static readonly Dictionary<string, string> Movements = new(StringComparer.Ordinal)
    {
        ["ISSUE"] = "Dare", ["TRANSFER_OUT"] = "Transfer (predat)", ["TRANSFER_IN"] = "Transfer (primit)", ["RETURN_OUT"] = "Restituire",
        ["RETURN_IN"] = "Restituire (depozitat)", ["WRITE_OFF"] = "Scoatere din folosință", ["REVERSAL"] = "Stornare",
    };

    public byte[] Print(InUseSheetDto sheet, CompanySnapshotDto company)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(company);
        var values = sheet.Value is not null;

        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4.Landscape());
            page.Margin(30);
            page.DefaultTextStyle(t => t.FontSize(9));
            page.Header().Column(c =>
            {
                c.Item().Text(company.Name).Bold().FontSize(12);
                c.Item().Text($"CUI {company.FiscalCode} · {company.TradeRegisterNo} · {company.Address}, {company.City}");
                c.Item().PaddingTop(12).AlignCenter().Text("FIȘA DE EVIDENȚĂ A OBIECTELOR DE INVENTAR ÎN FOLOSINȚĂ").Bold().FontSize(13);
                c.Item().AlignCenter().Text(string.Join(" · ", new[]
                {
                    sheet.EmployeeName is null ? null : $"Persoana: {sheet.EmployeeName}",
                    sheet.LocationName is null ? null : $"Locația: {sheet.LocationName}",
                    $"la data {Day(sheet.Date)}",
                }.Where(s => s is not null)));
            });
            page.Content().PaddingTop(12).Column(c =>
            {
                c.Spacing(8);
                c.Item().Text("I. OBIECTELE DE INVENTAR ÎN FOLOSINȚĂ").Bold();
                if (sheet.Positions.Count == 0)
                {
                    c.Item().Text("Nu sunt obiecte de inventar în folosință la această dată.");
                }
                else
                {
                    c.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.ConstantColumn(28);
                            cols.RelativeColumn(5);
                            cols.RelativeColumn(2);
                            cols.ConstantColumn(34);
                            cols.ConstantColumn(44);
                            cols.RelativeColumn(2);
                            cols.RelativeColumn(2);
                            cols.ConstantColumn(60);
                            cols.RelativeColumn(2);
                            cols.ConstantColumn(60);
                        });
                        Header(table, "Nr. crt.", "Denumirea", "Nr. individual", "U/M", "Cant.", "Valoare unitară", "Valoare", "Data dării", "Documentul",
                            "Confirmat");
                        var i = 0;
                        foreach (var p in sheet.Positions)
                        {
                            Cell(table, (++i).ToString(CultureInfo.InvariantCulture));
                            Cell(table, sheet.EmployeeId is null && p.EmployeeName is not null ? $"{p.ItemName} ({p.EmployeeName})" : p.ItemName);
                            Cell(table, p.IndividualNumber ?? string.Empty);
                            Cell(table, p.UomCode);
                            Cell(table, Qty(p.Quantity), right: true);
                            Cell(table, Money(p.UnitValue), right: true);
                            Cell(table, Money(p.Value), right: true);
                            Cell(table, Day(p.IssuedOn));
                            Cell(table, $"{p.TransactionCode} {p.IssueNumber}".Trim());
                            Cell(table, p.LastConfirmedOn is { } d ? Day(d) : "—");
                        }
                    });
                    if (values)
                    {
                        c.Item().AlignRight().Text($"Total valoare: {Money(sheet.Value)} lei").Bold();
                    }
                }

                c.Item().Text($"II. MIȘCĂRI DE LA {Day(sheet.FromDate ?? sheet.Date)} PÂNĂ LA {Day(sheet.Date)}").Bold();
                if (sheet.Movements.Count == 0)
                {
                    c.Item().Text("Fără mișcări în perioadă.");
                }
                else
                {
                    c.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.ConstantColumn(60);
                            cols.RelativeColumn(3);
                            cols.RelativeColumn(5);
                            cols.RelativeColumn(2);
                            cols.ConstantColumn(44);
                            cols.RelativeColumn(2);
                            cols.RelativeColumn(2);
                        });
                        Header(table, "Data", "Mișcarea", "Denumirea", "Nr. individual", "Cant.", "Valoare", "Documentul");
                        foreach (var m in sheet.Movements)
                        {
                            Cell(table, Day(m.MovementDate));
                            Cell(table, Movements.GetValueOrDefault(m.MovementType, m.MovementType));
                            Cell(table, m.ItemName);
                            Cell(table, m.IndividualNumber ?? string.Empty);
                            Cell(table, Qty(m.Quantity), right: true);
                            Cell(table, Money(m.Value), right: true);
                            Cell(table, $"{m.TransactionCode} {m.DocumentNumber}".Trim());
                        }
                    });
                }

                if (sheet.Assets is { } assets)
                {
                    c.Item().Text("III. MIJLOACELE FIXE ÎN RĂSPUNDEREA PERSOANEI").Bold();
                    if (assets.Count == 0)
                    {
                        c.Item().Text("Nu are mijloace fixe în răspundere la această dată.");
                    }
                    else
                    {
                        c.Item().Table(table =>
                        {
                            table.ColumnsDefinition(cols =>
                            {
                                cols.ConstantColumn(28);
                                cols.RelativeColumn(2);
                                cols.RelativeColumn(5);
                                cols.RelativeColumn(3);
                                cols.ConstantColumn(60);
                                cols.RelativeColumn(2);
                            });
                            Header(table, "Nr. crt.", "Nr. inventar", "Denumirea", "Locul", "De la", "Valoare de inventar");
                            var i = 0;
                            foreach (var a in assets)
                            {
                                Cell(table, (++i).ToString(CultureInfo.InvariantCulture));
                                Cell(table, a.InventoryNumber);
                                Cell(table, a.Name);
                                Cell(table, a.LocationName ?? string.Empty);
                                Cell(table, Day(a.Since));
                                Cell(table, Money(a.BookGross), right: true);
                            }
                        });
                    }
                }

                if (sheet.ThirdParty is { } goods)
                {
                    c.Item().Text(sheet.Assets is null ? "III. BUNURILE TERȚILOR ÎN GRIJA PERSOANEI" : "IV. BUNURILE TERȚILOR ÎN GRIJA PERSOANEI").Bold();
                    if (goods.Count == 0)
                    {
                        c.Item().Text("Nu are bunuri ale terților la această dată.");
                    }
                    else
                    {
                        c.Item().Table(table =>
                        {
                            table.ColumnsDefinition(cols =>
                            {
                                cols.ConstantColumn(28);
                                cols.RelativeColumn(2);
                                cols.RelativeColumn(4);
                                cols.RelativeColumn(3);
                                cols.ConstantColumn(36);
                                cols.ConstantColumn(60);
                                cols.RelativeColumn(2);
                            });
                            Header(table, "Nr. crt.", "Nr. inventar", "Denumirea", "Proprietarul", "Cont", "Primit la", "Valoare declarată");
                            var i = 0;
                            foreach (var g in goods)
                            {
                                Cell(table, (++i).ToString(CultureInfo.InvariantCulture));
                                Cell(table, g.InventoryNumber ?? string.Empty);
                                Cell(table, g.Name);
                                Cell(table, g.OwnerName);
                                Cell(table, g.OffBalanceAccountCode);
                                Cell(table, Day(g.ReceivedOn));
                                Cell(table, Money(g.DeclaredValue), right: true);
                            }
                        });
                    }

                    // Plan 5.1 (E10): primirile si restituirile bunurilor tertilor din perioada fisei.
                    if (sheet.ThirdPartyMovements is { Count: > 0 } moves)
                    {
                        c.Item().PaddingTop(4).Text("Mișcările bunurilor terților în perioadă").Bold();
                        c.Item().Table(table =>
                        {
                            table.ColumnsDefinition(cols =>
                            {
                                cols.ConstantColumn(60);
                                cols.ConstantColumn(60);
                                cols.RelativeColumn(2);
                                cols.RelativeColumn(4);
                                cols.RelativeColumn(3);
                                cols.RelativeColumn(2);
                            });
                            Header(table, "Data", "Mișcarea", "Nr. inventar", "Denumirea", "Proprietarul", "Valoare declarată");
                            foreach (var m in moves)
                            {
                                Cell(table, Day(m.Date));
                                Cell(table, m.Received ? "primit" : "restituit");
                                Cell(table, m.InventoryNumber ?? string.Empty);
                                Cell(table, m.Name);
                                Cell(table, m.OwnerName);
                                Cell(table, Money(m.DeclaredValue), right: true);
                            }
                        });
                    }
                }

                c.Item().Text(sheet.LastConfirmedOn is { } confirmed
                    ? $"Primirea tuturor pozițiilor a fost confirmată în aplicație; ultima confirmare completă: {Day(confirmed)}."
                    : "Primirea nu este confirmată în aplicație pentru toate pozițiile.");
                c.Item().PaddingTop(20).Row(r =>
                {
                    foreach (var role in new[] { "Predat (gestionar / responsabil)", "Primit (numele, semnătura)" })
                    {
                        r.RelativeItem().Column(s =>
                        {
                            s.Item().Text(role).Bold();
                            s.Item().PaddingTop(30).Text("....................................");
                        });
                    }
                });
            });
            page.Footer().AlignRight().Text(t => { t.Span("Pagina "); t.CurrentPageNumber(); t.Span(" din "); t.TotalPages(); });
        })).GeneratePdf();
    }

    private static void Header(TableDescriptor table, params string[] heads) => table.Header(h =>
    {
        foreach (var head in heads)
        {
            h.Cell().Border(0.5f).Background(Colors.Grey.Lighten3).Padding(3).Text(head).Bold().FontSize(8);
        }
    });

    private static void Cell(TableDescriptor table, string text, bool right = false)
    {
        var cell = table.Cell().Border(0.5f).Padding(3);
        (right ? cell.AlignRight() : cell).Text(text);
    }

    private static string Day(DateOnly d) => d.ToString("dd.MM.yyyy", Romanian);

    private static string Qty(string invariant) => decimal.Parse(invariant, CultureInfo.InvariantCulture).ToString("0.######", Romanian);

    private static string Money(string? invariant) => invariant is null
        ? string.Empty
        : decimal.Round(decimal.Parse(invariant, CultureInfo.InvariantCulture), 2, MidpointRounding.AwayFromZero).ToString("N2", Romanian);
}
