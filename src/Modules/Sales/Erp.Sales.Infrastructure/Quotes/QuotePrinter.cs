using System.Globalization;
using Erp.Core.Contracts;
using Erp.Sales.Application.Quotes;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Erp.Sales.Infrastructure.Quotes;

/// <summary>
/// PDF-ul ofertei catre client (02.03, V3 3.1, 3.3, 3.7): numarul si revizia („Revizia N, inlocuieste revizia N−1”), firma si clientul, valabilitatea, liniile
/// cu codul clientului, alternativele (grupul si „alternativa”) si optionalele marcate, livrarile cerute si termenul, totalurile (doar principalele, fara
/// optionale) si valoarea maxima posibila, conditiile si nota catre client. Liniile de text apar ca paragrafe in tabel.
/// </summary>
public sealed class QuotePrinter : IQuotePrinter
{
    private static readonly CultureInfo Ro = CultureInfo.GetCultureInfo("ro-RO");

    public byte[] Print(QuoteDetail quote, CompanySnapshotDto company)
    {
        ArgumentNullException.ThrowIfNull(quote);
        ArgumentNullException.ThrowIfNull(company);
        var h = quote.Header;
        static string Amount(decimal value) => value.ToString("N2", Ro);
        static string Qty(decimal value) => value.ToString("0.######", Ro);
        static string Day(DateOnly value) => value.ToString("dd.MM.yyyy", Ro);
        var title = h.Revision > 0 ? $"OFERTA {h.Number} · Revizia {h.Revision}" : $"OFERTA {h.Number}";
        var showCustomerCode = quote.Lines.Any(l => !string.IsNullOrWhiteSpace(l.CustomerItemCode));
        var showDiscount = quote.Lines.Any(l => l.ManualDiscountPct != 0);

        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(30);
            page.DefaultTextStyle(t => t.FontSize(8.5f));
            page.Header().Column(c =>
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
                        right.Item().Text(h.PartnerName);
                        if (h.ContactName is not null)
                        {
                            right.Item().Text($"În atenția: {h.ContactName}");
                        }

                        if (h.CustomerRfqRef is not null)
                        {
                            right.Item().Text($"Cererea dumneavoastră: {h.CustomerRfqRef}{(h.CustomerRfqDate is { } d ? " din " + Day(d) : string.Empty)}");
                        }
                    });
                });
                c.Item().PaddingTop(8).Text(title).Bold().FontSize(14);
                c.Item().Text($"Data: {Day(h.DocDate)} · Valabilă până la: {Day(h.ValidUntil)} · Moneda: {h.CurrencyCode} · Agent: {h.SalesAgentName ?? h.CreatedByName}");
                if (h.Revision > 0)
                {
                    c.Item().Text($"Revizia {h.Revision} înlocuiește revizia {h.Revision - 1}.").Italic();
                }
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
                        if (showCustomerCode)
                        {
                            cols.RelativeColumn(1.8f);
                        }

                        cols.ConstantColumn(30);
                        cols.RelativeColumn(1.3f);
                        cols.RelativeColumn(1.4f);
                        if (showDiscount)
                        {
                            cols.ConstantColumn(38);
                        }

                        cols.ConstantColumn(34);
                        cols.RelativeColumn(1.6f);
                    });
                    var columns = 8 + (showCustomerCode ? 1 : 0) + (showDiscount ? 1 : 0);
                    static IContainer HeadCell(IContainer x) => x.Background(Colors.Grey.Lighten3).BorderBottom(1).PaddingVertical(4).PaddingHorizontal(3);
                    static IContainer BodyCell(IContainer x) => x.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).PaddingVertical(3).PaddingHorizontal(3);
                    table.Header(head =>
                    {
                        head.Cell().Element(HeadCell).Text("#").Bold();
                        head.Cell().Element(HeadCell).Text("Cod").Bold();
                        head.Cell().Element(HeadCell).Text("Denumire").Bold();
                        if (showCustomerCode)
                        {
                            head.Cell().Element(HeadCell).Text("Codul dvs.").Bold();
                        }

                        head.Cell().Element(HeadCell).Text("UM").Bold();
                        head.Cell().Element(HeadCell).AlignRight().Text("Cantitate").Bold();
                        head.Cell().Element(HeadCell).AlignRight().Text("Preț").Bold();
                        if (showDiscount)
                        {
                            head.Cell().Element(HeadCell).AlignRight().Text("Disc. %").Bold();
                        }

                        head.Cell().Element(HeadCell).AlignRight().Text("TVA %").Bold();
                        head.Cell().Element(HeadCell).AlignRight().Text("Valoare").Bold();
                    });
                    foreach (var l in quote.Lines)
                    {
                        if (l.Kind == QuoteLineKind.Text)
                        {
                            table.Cell().ColumnSpan((uint)columns).Element(BodyCell).Text(l.Description ?? string.Empty).Italic();
                            continue;
                        }

                        var mark = l.AlternativeGroup is not null
                            ? (l.IsPrincipal ? $" [{l.AlternativeGroup}]" : $" [{l.AlternativeGroup}, alternativă]")
                            : l.IsOptional ? " [opțional]" : string.Empty;
                        table.Cell().Element(BodyCell).Text(l.LineNo.ToString(CultureInfo.InvariantCulture));
                        table.Cell().Element(BodyCell).Text(l.VariantCode ?? string.Empty);
                        table.Cell().Element(BodyCell).Column(d =>
                        {
                            d.Item().Text(x =>
                            {
                                x.Span(l.Description ?? l.VariantName ?? string.Empty);
                                if (mark.Length > 0)
                                {
                                    x.Span(mark).Italic().FontColor(Colors.Grey.Darken2);
                                }
                            });
                            var deliveries = l.Schedules.Count > 1 || l.LeadTimeText is not null
                                ? string.Join(", ", l.Schedules.Select(s => $"{Day(s.RequestedDate)}: {Qty(s.Qty)}"))
                                : null;
                            if (!string.IsNullOrEmpty(deliveries))
                            {
                                d.Item().Text($"Livrări: {deliveries}").FontSize(7.5f).FontColor(Colors.Grey.Darken1);
                            }

                            if (l.LeadTimeText is not null)
                            {
                                d.Item().Text($"Termen: {l.LeadTimeText}").FontSize(7.5f).FontColor(Colors.Grey.Darken1);
                            }
                        });
                        if (showCustomerCode)
                        {
                            table.Cell().Element(BodyCell).Text(l.CustomerItemCode ?? string.Empty);
                        }

                        table.Cell().Element(BodyCell).Text(l.UomCode ?? string.Empty);
                        table.Cell().Element(BodyCell).AlignRight().Text(l.Qty is { } q ? Qty(q) : string.Empty);
                        table.Cell().Element(BodyCell).AlignRight().Text(l.UnitPrice is { } p ? p.ToString("0.00####", Ro) : "—");
                        if (showDiscount)
                        {
                            table.Cell().Element(BodyCell).AlignRight().Text(l.ManualDiscountPct == 0 ? string.Empty : Qty(l.ManualDiscountPct));
                        }

                        table.Cell().Element(BodyCell).AlignRight().Text(l.VatPercent is { } v ? Qty(v) : string.Empty);
                        table.Cell().Element(BodyCell).AlignRight().Text(Amount(l.NetAmount));
                    }
                });
                c.Item().AlignRight().Width(260).Table(totals =>
                {
                    totals.ColumnsDefinition(cols =>
                    {
                        cols.RelativeColumn();
                        cols.ConstantColumn(110);
                    });
                    totals.Cell().PaddingVertical(2).Text("Valoare fără TVA");
                    totals.Cell().PaddingVertical(2).AlignRight().Text($"{Amount(h.NetAmount)} {h.CurrencyCode}");
                    totals.Cell().PaddingVertical(2).Text("TVA");
                    totals.Cell().PaddingVertical(2).AlignRight().Text($"{Amount(h.VatAmount)} {h.CurrencyCode}");
                    totals.Cell().BorderTop(1).PaddingVertical(3).Text("Total").Bold().FontSize(10);
                    totals.Cell().BorderTop(1).PaddingVertical(3).AlignRight().Text($"{Amount(h.TotalAmount)} {h.CurrencyCode}").Bold().FontSize(10);
                    if (h.MaxNetAmount != h.NetAmount)
                    {
                        totals.Cell().PaddingVertical(2).Text("Valoare maximă fără TVA (cu alternativele și opționalele)").FontSize(7.5f);
                        totals.Cell().PaddingVertical(2).AlignRight().Text($"{Amount(h.MaxNetAmount)} {h.CurrencyCode}").FontSize(7.5f);
                    }
                });
                if (quote.Lines.Any(l => l.AlternativeGroup is not null || l.IsOptional))
                {
                    c.Item().Text("Totalul cuprinde alternativa principală a fiecărui grup; alternativele și liniile opționale nu sunt incluse.").FontSize(7.5f).Italic();
                }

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

                        if (h.RequestedDate is { } rd)
                        {
                            x.Span("  ·  Livrare cerută: ").SemiBold();
                            x.Span(Day(rd));
                        }
                    });
                    terms.Item().Text($"Prețurile și condițiile sunt garantate până la {Day(h.ValidUntil)} inclusiv.");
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
            page.Footer().AlignRight().Text(x =>
            {
                x.Span(h.Number ?? string.Empty);
                x.Span(" · ");
                x.CurrentPageNumber();
                x.Span(" / ");
                x.TotalPages();
            });
        })).GeneratePdf();
    }
}
