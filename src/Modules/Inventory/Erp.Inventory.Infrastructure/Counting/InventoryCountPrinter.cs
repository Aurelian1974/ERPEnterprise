using System.Globalization;
using Erp.Core.Contracts;
using Erp.Inventory.Application.Counting;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Erp.Inventory.Infrastructure.Counting;

/// <summary>
/// Tipariturile inventarului (02.05, S6 3.9; OMFP 2634/2015 formularul 14-3-12, OMFP 2861/2009): lista de inventariere pe lista de numarare si
/// procesul-verbal de inventariere. QuestPDF, licenta din configurarea instalarii.
/// </summary>
public sealed class InventoryCountPrinter : IInventoryCountPrinter
{
    private static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");

    private static readonly string[] Types = ["", "anual", "periodic", "la predarea gestiunii", "inopinat", "la un eveniment"];

    private static string Number(string? value, string format = "N2") =>
        value is null ? "" : decimal.Parse(value, CultureInfo.InvariantCulture).ToString(format, Romanian);

    private static string Qty(string? value) => Number(value, "#,##0.######");

    private static void Header(PageDescriptor page, CompanySnapshotDto company, string title, string subtitle)
    {
        page.Size(PageSizes.A4.Landscape());
        page.Margin(30);
        page.DefaultTextStyle(t => t.FontSize(9));
        page.Header().Column(c =>
        {
            c.Item().Text(company.Name).Bold().FontSize(11);
            c.Item().Text($"CUI {company.FiscalCode} · {company.TradeRegisterNo} · {company.Address}, {company.City}");
            c.Item().PaddingTop(10).AlignCenter().Text(title).Bold().FontSize(13);
            c.Item().AlignCenter().Text(subtitle);
        });
        page.Footer().AlignRight().Text(t => { t.Span("Pagina "); t.CurrentPageNumber(); t.Span(" din "); t.TotalPages(); });
    }

    private static void Signatures(ColumnDescriptor column, InventoryCountDto count)
    {
        column.Item().PaddingTop(20).Row(r =>
        {
            foreach (var m in count.Commission)
            {
                var role = m.Role switch { 1 => "Președinte", 2 => "Membru", _ => "Gestionar (asistă)" };
                r.RelativeItem().Column(s => { s.Item().Text(role).Bold(); s.Item().Text(m.Name); s.Item().PaddingTop(20).Text("Semnătura"); });
            }
        });
    }

    public byte[] PrintList(InventoryCountDto count, InventoryListDto list, IReadOnlyList<InventoryListLineDto> lines, CompanySnapshotDto company)
    {
        ArgumentNullException.ThrowIfNull(count);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(company);
        var withBook = lines.Any(l => l.BookQty is not null);
        var headers = withBook
            ? new[] { "Nr.", "Cod", "Denumire", "Lot / serie", "UM", "Faptic", "Preț unitar", "Valoare", "Scriptic", "Diferență" }
            : ["Nr.", "Cod", "Denumire", "Lot / serie", "UM", "Faptic", "Preț unitar", "Valoare"];

        return Document.Create(document => document.Page(page =>
        {
            Header(page, company, "LISTA DE INVENTARIERE", $"{count.Number} · gestiunea {count.WarehouseCode} {count.WarehouseName} · lista {list.ListNo} {list.Name}" +
                (count.ReferenceAt is { } at ? $" · data {TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(at, DateTimeKind.Utc), RomaniaTime.Zone).ToString("dd.MM.yyyy HH:mm", Romanian)}" : "") +
                (withBook ? " · exemplarul comisiei" : ""));
            page.Content().PaddingTop(12).Column(c =>
            {
                c.Item().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(28);
                        cols.RelativeColumn(2);
                        cols.RelativeColumn(4);
                        cols.RelativeColumn(2);
                        cols.ConstantColumn(34);
                        for (var i = 5; i < headers.Length; i++)
                        {
                            cols.RelativeColumn(2);
                        }
                    });
                    table.Header(h =>
                    {
                        foreach (var head in headers)
                        {
                            h.Cell().BorderBottom(1).Padding(2).Text(head).Bold();
                        }
                    });
                    var row = 0;
                    foreach (var l in lines)
                    {
                        var counted = l.FinalQty ?? l.Round3 ?? l.Round2 ?? l.Round1;
                        var value = counted is not null && l.UnitCost is not null
                            ? (decimal.Parse(counted, CultureInfo.InvariantCulture) * decimal.Parse(l.UnitCost, CultureInfo.InvariantCulture)).ToString("N2", Romanian)
                            : "";
                        table.Cell().Padding(2).Text((++row).ToString(Romanian));
                        table.Cell().Padding(2).Text(l.VariantCode);
                        table.Cell().Padding(2).Text(l.VariantName);
                        table.Cell().Padding(2).Text(l.SerialNo ?? l.LotCode ?? l.NewLotCode ?? "");
                        table.Cell().Padding(2).Text(l.BaseUomCode ?? "");
                        table.Cell().Padding(2).AlignRight().Text(Qty(counted));
                        table.Cell().Padding(2).AlignRight().Text(Number(l.UnitCost));
                        table.Cell().Padding(2).AlignRight().Text(value);
                        if (withBook)
                        {
                            var diff = counted is not null && l.BookQty is not null
                                ? (decimal.Parse(counted, CultureInfo.InvariantCulture) - decimal.Parse(l.BookQty, CultureInfo.InvariantCulture))
                                    .ToString("#,##0.######", Romanian)
                                : "";
                            table.Cell().Padding(2).AlignRight().Text(Qty(l.BookQty));
                            table.Cell().Padding(2).AlignRight().Text(diff);
                        }
                    }
                });
                Signatures(c, count);
            });
        })).GeneratePdf();
    }

    public byte[] PrintMinutes(InventoryCountDto count, InventorySettlementDto settlement, IReadOnlyList<InventoryDifferenceDto> differences,
        CompanySnapshotDto company)
    {
        ArgumentNullException.ThrowIfNull(count);
        ArgumentNullException.ThrowIfNull(settlement);
        ArgumentNullException.ThrowIfNull(differences);
        ArgumentNullException.ThrowIfNull(company);
        var s = settlement.Summary;

        return Document.Create(document => document.Page(page =>
        {
            Header(page, company, "PROCES-VERBAL DE INVENTARIERE", $"{count.Number} · gestiunea {count.WarehouseCode} {count.WarehouseName}" +
                (count.ReferenceAt is { } at ? $" · data de referință {TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(at, DateTimeKind.Utc), RomaniaTime.Zone).ToString("dd.MM.yyyy HH:mm", Romanian)}" : ""));
            page.Content().PaddingTop(12).Column(c =>
            {
                c.Spacing(8);
                c.Item().Text($"Inventar {Types[(int)count.CountType]}" + (count.DecisionNo is null ? "" :
                    $", decizia nr. {count.DecisionNo}{(count.DecisionDate is { } d ? $" din {d.ToString("dd.MM.yyyy", Romanian)}" : "")}") +
                    (count.Scope.Count == 0 ? ", toată gestiunea." : $", perimetrul: {string.Join(", ", count.Scope.Select(x => x.ItemGroupName ?? x.VariantCode ?? x.BinPrefix))}."));
                if (count.StartDeclaration is not null)
                {
                    c.Item().Text($"Declarația de început a gestionarului: {count.StartDeclaration}");
                }

                c.Item().Text("Rezultatul inventarierii").Bold();
                c.Item().Table(table =>
                {
                    table.ColumnsDefinition(cols => { cols.RelativeColumn(3); cols.RelativeColumn(2); });
                    foreach (var (label, value) in new[]
                    {
                        ("Plusuri", s.PlusValue), ("Minusuri", s.MinusValue), ("Din care perisabilități în limita normei", s.ShrinkageValue),
                        ("Compensări", s.CompensatedValue), ("Corecții de lot", s.LotCorrectionValue), ("Lipsuri imputabile", s.ChargeableValue),
                        ("Lipsuri neimputabile", s.NonChargeableValue),
                    })
                    {
                        table.Cell().Padding(2).Text(label);
                        table.Cell().Padding(2).AlignRight().Text($"{Number(value)} lei");
                    }
                });

                c.Item().Text("Diferențe constatate").Bold();
                c.Item().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.RelativeColumn(2); cols.RelativeColumn(4); cols.RelativeColumn(2);
                        for (var i = 0; i < 9; i++)
                        {
                            cols.RelativeColumn(2);
                        }
                    });
                    table.Header(h =>
                    {
                        foreach (var head in new[] { "Cod", "Denumire", "Lot / serie", "Scriptic", "Faptic", "Diferență", "Cost unitar", "Valoare",
                                     "Perisabil.", "Compensat", "Imputabil", "Neimputabil" })
                        {
                            h.Cell().BorderBottom(1).Padding(2).Text(head).Bold();
                        }
                    });
                    foreach (var d in differences)
                    {
                        table.Cell().Padding(2).Text(d.VariantCode);
                        table.Cell().Padding(2).Text(d.VariantName + (d.IsForeignSerial ? " (serie din altă gestiune)" : ""));
                        table.Cell().Padding(2).Text(d.SerialNo ?? d.LotCode ?? d.NewLotCode ?? "");
                        table.Cell().Padding(2).AlignRight().Text(Qty(d.BookQty));
                        table.Cell().Padding(2).AlignRight().Text(Qty(d.CountedQty));
                        table.Cell().Padding(2).AlignRight().Text(Qty(d.DiffQty));
                        table.Cell().Padding(2).AlignRight().Text(Number(d.UnitCost));
                        table.Cell().Padding(2).AlignRight().Text(Number(d.DiffValue));
                        table.Cell().Padding(2).AlignRight().Text(Qty(d.ShrinkageQty));
                        table.Cell().Padding(2).AlignRight().Text(Qty(d.CompensatedQty));
                        table.Cell().Padding(2).AlignRight().Text(Qty(d.ChargeableQty));
                        table.Cell().Padding(2).AlignRight().Text(Qty(d.NonChargeableQty));
                    }
                });

                if (settlement.Shrinkage.Any(x => x.ShrinkageNormId is not null))
                {
                    c.Item().Text("Perisabilități").Bold();
                    foreach (var x in settlement.Shrinkage.Where(x => x.ShrinkageNormId is not null))
                    {
                        c.Item().Text($"{x.VariantCode}: normă {Qty(x.Percent)}% din {(x.Base == 1 ? "ieșiri" : "stocul mediu")} {Qty(x.BaseQty)}, " +
                            $"admis {Qty(x.AdmittedQty)}, aplicat {Qty(x.ShrinkageQty)} ({x.LegalReference})");
                    }
                }

                foreach (var pair in settlement.Pairs)
                {
                    c.Item().Text(pair.Kind == 1
                        ? $"Compensare {pair.MinusVariantCode} ↔ {pair.PlusVariantCode} ({pair.ConfusableGroupCode}): {Qty(pair.Qty)}, diferența de valoare {Number(pair.ValueDiff)} lei"
                        : $"Corecție de lot {pair.MinusVariantCode}: {pair.MinusLotCode} → {pair.PlusLotCode}, {Qty(pair.Qty)}");
                }

                if (settlement.Imputations.Count > 0)
                {
                    c.Item().Text("Imputări").Bold();
                    foreach (var person in settlement.Imputations.GroupBy(i => i.PersonName))
                    {
                        var amount = person.Sum(i => decimal.Parse(i.Amount, CultureInfo.InvariantCulture));
                        var vat = person.Sum(i => decimal.Parse(i.VatAmount, CultureInfo.InvariantCulture));
                        c.Item().Text($"{person.Key}: {amount.ToString("N2", Romanian)} lei + TVA {vat.ToString("N2", Romanian)} lei");
                    }
                }

                if (count.Notes is not null)
                {
                    c.Item().Text($"Observații: {count.Notes}");
                }

                Signatures(c, count);
            });
        })).GeneratePdf();
    }
}
