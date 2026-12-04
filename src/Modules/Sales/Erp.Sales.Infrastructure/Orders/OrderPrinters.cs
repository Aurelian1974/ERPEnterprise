using System.Globalization;
using Erp.Core.Contracts;
using Erp.Sales.Application.Orders;
using Erp.Sales.Application.Proformas;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Contracts;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Erp.Sales.Infrastructure.Orders;

/// <summary>Elementele comune PDF-urilor de vanzare: antetul firmei si al clientului, tabelul, totalurile si subsolul cu numarul paginii.</summary>
internal static class SalesPdf
{
    public static readonly CultureInfo Ro = CultureInfo.GetCultureInfo("ro-RO");

    public static string Amount(decimal value) => value.ToString("N2", Ro);

    public static string Qty(decimal value) => value.ToString("0.######", Ro);

    public static string Day(DateOnly value) => value.ToString("dd.MM.yyyy", Ro);

    public static IContainer HeadCell(IContainer x) => x.Background(Colors.Grey.Lighten3).BorderBottom(1).PaddingVertical(4).PaddingHorizontal(3);

    public static IContainer BodyCell(IContainer x) => x.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).PaddingVertical(3).PaddingHorizontal(3);

    public static void Parties(ColumnDescriptor c, CompanySnapshotDto company, string partnerName, IEnumerable<string> partnerLines)
    {
        c.Item().Row(r =>
        {
            r.RelativeItem().Column(left =>
            {
                left.Item().Text(company.Name).Bold().FontSize(12);
                left.Item().Text($"CUI {company.FiscalCode} · {company.TradeRegisterNo}");
                left.Item().Text($"{company.Address}, {company.City}");
            });
            r.RelativeItem().Column(right =>
            {
                right.Item().Text("Client").Bold();
                right.Item().Text(partnerName);
                foreach (var line in partnerLines)
                {
                    right.Item().Text(line);
                }
            });
        });
    }

    public static void Totals(ColumnDescriptor c, decimal net, decimal vat, decimal total, string currency, IEnumerable<(string Label, string Value)> extra)
    {
        c.Item().AlignRight().Width(260).Table(t =>
        {
            t.ColumnsDefinition(cols =>
            {
                cols.RelativeColumn();
                cols.ConstantColumn(110);
            });
            t.Cell().PaddingVertical(2).Text("Valoare fără TVA");
            t.Cell().PaddingVertical(2).AlignRight().Text($"{Amount(net)} {currency}");
            t.Cell().PaddingVertical(2).Text("TVA");
            t.Cell().PaddingVertical(2).AlignRight().Text($"{Amount(vat)} {currency}");
            t.Cell().BorderTop(1).PaddingVertical(3).Text("Total").Bold().FontSize(10);
            t.Cell().BorderTop(1).PaddingVertical(3).AlignRight().Text($"{Amount(total)} {currency}").Bold().FontSize(10);
            foreach (var (label, value) in extra)
            {
                t.Cell().PaddingVertical(2).Text(label);
                t.Cell().PaddingVertical(2).AlignRight().Text(value);
            }
        });
    }

    public static void Footer(PageDescriptor page, string? number) =>
        page.Footer().AlignRight().Text(x =>
        {
            x.Span(number ?? string.Empty);
            x.Span(" · ");
            x.CurrentPageNumber();
            x.Span(" / ");
            x.TotalPages();
        });
}

/// <summary>
/// PDF-ul confirmarii comenzii (V3 3.7): numarul si revizia, referinta clientului, liniile cu codul clientului, cantitatea, pretul, TVA-ul si livrarile
/// cu data promisa, totalurile, termenul de plata, avansul cerut si nota catre client.
/// </summary>
public sealed class OrderPrinter : IOrderPrinter
{
    public byte[] Print(SalesOrderDetail order, CompanySnapshotDto company)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(company);
        var h = order.Header;
        var title = h.Revision > 0 ? $"CONFIRMARE DE COMANDĂ {h.Number} · Revizia {h.Revision}" : $"CONFIRMARE DE COMANDĂ {h.Number}";
        var partnerLines = new List<string>();
        if (h.CustomerOrderRef is not null)
        {
            partnerLines.Add($"Comanda dumneavoastră: {h.CustomerOrderRef}{(h.CustomerOrderDate is { } d ? " din " + SalesPdf.Day(d) : string.Empty)}");
        }

        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(30);
            page.DefaultTextStyle(t => t.FontSize(8.5f));
            page.Header().Column(c =>
            {
                SalesPdf.Parties(c, company, h.PartnerName, partnerLines);
                c.Item().PaddingTop(8).Text(title).Bold().FontSize(14);
                c.Item().Text($"Data: {SalesPdf.Day(h.DocDate)} · Moneda: {h.CurrencyCode} · Agent: {h.SalesAgentName ?? h.CreatedByName}");
            });
            page.Content().PaddingTop(10).Column(c =>
            {
                c.Spacing(10);
                c.Item().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(22);
                        cols.RelativeColumn(2);
                        cols.RelativeColumn(4.5f);
                        cols.ConstantColumn(30);
                        cols.RelativeColumn(1.3f);
                        cols.RelativeColumn(1.4f);
                        cols.ConstantColumn(34);
                        cols.RelativeColumn(1.6f);
                    });
                    table.Header(head =>
                    {
                        foreach (var (text, right) in new[] { ("#", false), ("Cod", false), ("Denumire", false), ("UM", false), ("Cantitate", true), ("Preț", true),
                            ("TVA %", true), ("Valoare", true) })
                        {
                            var cell = head.Cell().Element(SalesPdf.HeadCell);
                            (right ? cell.AlignRight() : cell).Text(text).Bold();
                        }
                    });
                    foreach (var l in order.Lines)
                    {
                        if (l.Kind == QuoteLineKind.Text)
                        {
                            table.Cell().ColumnSpan(8).Element(SalesPdf.BodyCell).Text(l.Description ?? string.Empty).Italic();
                            continue;
                        }

                        table.Cell().Element(SalesPdf.BodyCell).Text(l.LineNo.ToString(CultureInfo.InvariantCulture));
                        table.Cell().Element(SalesPdf.BodyCell).Text(l.CustomerItemCode is null ? l.VariantCode ?? string.Empty : $"{l.VariantCode} / {l.CustomerItemCode}");
                        table.Cell().Element(SalesPdf.BodyCell).Column(d =>
                        {
                            d.Item().Text(l.Description ?? l.VariantName ?? string.Empty);
                            var deliveries = string.Join(", ", l.Schedules.Select(s =>
                                $"{SalesPdf.Qty(s.Qty)} promis {(s.PromisedDate is { } p ? SalesPdf.Day(p) : "de confirmat")}"));
                            if (deliveries.Length > 0)
                            {
                                d.Item().Text($"Livrări: {deliveries}").FontSize(7.5f).FontColor(Colors.Grey.Darken1);
                            }
                        });
                        table.Cell().Element(SalesPdf.BodyCell).Text(l.UomCode ?? string.Empty);
                        table.Cell().Element(SalesPdf.BodyCell).AlignRight().Text(l.Qty is { } q ? SalesPdf.Qty(q) : string.Empty);
                        table.Cell().Element(SalesPdf.BodyCell).AlignRight().Text(l.UnitPrice is { } p ? p.ToString("0.00####", SalesPdf.Ro) : "—");
                        table.Cell().Element(SalesPdf.BodyCell).AlignRight().Text(l.VatPercent is { } v ? SalesPdf.Qty(v) : string.Empty);
                        table.Cell().Element(SalesPdf.BodyCell).AlignRight().Text(SalesPdf.Amount(l.NetAmount));
                    }
                });
                var extra = new List<(string, string)>();
                if (h.AdvanceAmount > 0)
                {
                    extra.Add(($"Avans cerut ({SalesPdf.Qty(h.AdvancePct)}%)", $"{SalesPdf.Amount(h.AdvanceAmount)} {h.CurrencyCode}"));
                }

                SalesPdf.Totals(c, h.NetAmount, h.VatAmount, h.TotalAmount, h.CurrencyCode, extra);
                c.Item().Column(terms =>
                {
                    terms.Spacing(2);
                    terms.Item().Text("Condiții").Bold();
                    terms.Item().Text(x =>
                    {
                        x.Span("Termen de plată: ").SemiBold();
                        x.Span($"{h.PaymentTermDays} zile");
                        if (h.Incoterm is not null)
                        {
                            x.Span("  ·  Incoterm: ").SemiBold();
                            x.Span($"{h.Incoterm}{(h.IncotermPlace is null ? string.Empty : " " + h.IncotermPlace)}");
                        }

                        x.Span("  ·  Livrări parțiale: ").SemiBold();
                        x.Span(h.AllowPartialDelivery ? "da" : "nu");
                    });
                    if (h.AdvanceAmount > 0)
                    {
                        terms.Item().Text("Livrarea începe după încasarea avansului.");
                    }

                    if (!string.IsNullOrWhiteSpace(h.NoteToCustomer))
                    {
                        terms.Item().Text(x =>
                        {
                            x.Span("Observații: ").SemiBold();
                            x.Span(h.NoteToCustomer);
                        });
                    }
                });
            });
            SalesPdf.Footer(page, h.Number);
        })).GeneratePdf();
    }
}

/// <summary>
/// PDF-ul proformei (V3 3.11): „Factură proformă — nu este document fiscal”, scadenta, liniile (pentru avans, „Avans X% pentru comanda CV …” pe cote),
/// totalurile, incasat si de plata, cu rugamintea de a mentiona numarul proformei la plata.
/// </summary>
public sealed class ProformaPrinter : IProformaPrinter
{
    public byte[] Print(ProformaDetail proforma, CompanySnapshotDto company)
    {
        ArgumentNullException.ThrowIfNull(proforma);
        ArgumentNullException.ThrowIfNull(company);
        var h = proforma.Header;
        var source = h.SalesOrderNumber is not null ? $"Comanda: {h.SalesOrderNumber}" : h.SalesQuoteNumber is not null ? $"Oferta: {h.SalesQuoteNumber}" : null;
        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(30);
            page.DefaultTextStyle(t => t.FontSize(8.5f));
            page.Header().Column(c =>
            {
                SalesPdf.Parties(c, company, h.PartnerName, source is null ? [] : [source]);
                c.Item().PaddingTop(8).Text($"FACTURĂ PROFORMĂ {h.Number ?? "(ciornă)"}").Bold().FontSize(14);
                c.Item().Text("Nu este document fiscal.").Italic();
                c.Item().Text($"Data: {SalesPdf.Day(h.DocDate)} · Scadența: {SalesPdf.Day(h.DueDate)} · Moneda: {h.CurrencyCode}");
            });
            page.Content().PaddingTop(10).Column(c =>
            {
                c.Spacing(10);
                c.Item().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(22);
                        cols.RelativeColumn(5);
                        cols.ConstantColumn(30);
                        cols.RelativeColumn(1.3f);
                        cols.RelativeColumn(1.4f);
                        cols.ConstantColumn(34);
                        cols.RelativeColumn(1.6f);
                        cols.RelativeColumn(1.4f);
                    });
                    table.Header(head =>
                    {
                        foreach (var (text, right) in new[] { ("#", false), ("Denumire", false), ("UM", false), ("Cantitate", true), ("Preț", true), ("TVA %", true),
                            ("Valoare", true), ("TVA", true) })
                        {
                            var cell = head.Cell().Element(SalesPdf.HeadCell);
                            (right ? cell.AlignRight() : cell).Text(text).Bold();
                        }
                    });
                    foreach (var l in proforma.Lines)
                    {
                        table.Cell().Element(SalesPdf.BodyCell).Text(l.LineNo.ToString(CultureInfo.InvariantCulture));
                        table.Cell().Element(SalesPdf.BodyCell).Text(l.VariantCode is null ? l.Description : $"{l.VariantCode} · {l.Description}");
                        table.Cell().Element(SalesPdf.BodyCell).Text(l.UomCode ?? string.Empty);
                        table.Cell().Element(SalesPdf.BodyCell).AlignRight().Text(l.Qty is { } q ? SalesPdf.Qty(q) : string.Empty);
                        table.Cell().Element(SalesPdf.BodyCell).AlignRight().Text(l.UnitPrice is { } p ? p.ToString("0.00####", SalesPdf.Ro) : string.Empty);
                        table.Cell().Element(SalesPdf.BodyCell).AlignRight().Text(SalesPdf.Qty(l.VatPercent));
                        table.Cell().Element(SalesPdf.BodyCell).AlignRight().Text(SalesPdf.Amount(l.NetAmount));
                        table.Cell().Element(SalesPdf.BodyCell).AlignRight().Text(SalesPdf.Amount(l.VatAmount));
                    }
                });
                var extra = new List<(string, string)>();
                if (h.PaidAmount > 0)
                {
                    extra.Add(("Încasat", $"{SalesPdf.Amount(h.PaidAmount)} {h.CurrencyCode}"));
                    extra.Add(("De plată", $"{SalesPdf.Amount(Math.Max(0, h.TotalAmount - h.PaidAmount))} {h.CurrencyCode}"));
                }

                SalesPdf.Totals(c, h.NetAmount, h.VatAmount, h.TotalAmount, h.CurrencyCode, extra);
                c.Item().Text($"Vă rugăm să menționați numărul proformei ({h.Number}) în detaliile plății.");
                if (!string.IsNullOrWhiteSpace(h.Note))
                {
                    c.Item().Text(h.Note);
                }
            });
            SalesPdf.Footer(page, h.Number);
        })).GeneratePdf();
    }
}
