using System.Globalization;
using Erp.Sales.Application.EInvoices;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Contracts;
using Erp.Sales.Infrastructure.Orders;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Erp.Sales.Infrastructure.Invoices;

/// <summary>
/// PDF-ul facturii (V5.6; Codul fiscal art. 319 alin. 20): numarul si datele, furnizorul (CUI, Registrul Comertului, adresa, IBAN) si cumparatorul (codul
/// fiscal, adresa), liniile cu UM, cantitatea, pretul, valoarea si TVA-ul, rezumatul TVA pe cote cu motivele de scutire, totalurile in moneda facturii si
/// in lei, avansul regularizat si de plata, scadentele, mentiunile (TVA la incasare, mentiunile legale, nota). Ciorna poarta „nu este document fiscal”.
/// </summary>
public sealed class InvoicePrinter : IInvoicePrinter
{
    public byte[] Print(SalesInvoiceDetail invoice, EInvoiceSource parties)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(parties);
        var h = invoice.Header;
        var seller = parties.Seller;
        var buyer = parties.Buyer;
        var draft = h.Status == SalesInvoiceStatus.Draft || h.Number is null;
        var title = h.InvoiceKind == SalesInvoiceKind.Advance ? "FACTURĂ DE AVANS" : "FACTURĂ";
        var foreign = h.CurrencyCode != "RON";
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
                        left.Item().Text("Furnizor").Bold();
                        left.Item().Text(seller.Name).Bold().FontSize(11);
                        left.Item().Text($"CUI {(seller.VatPayer ? "RO" : string.Empty)}{seller.FiscalCode}{(seller.TradeRegisterNo is null ? string.Empty : " · " + seller.TradeRegisterNo)}");
                        left.Item().Text(Address(seller.Address, seller.City, seller.CountyCode, seller.CountryCode));
                        if (parties.Header.PayeeIban is { } iban)
                        {
                            left.Item().Text($"IBAN {iban}");
                        }
                    });
                    r.ConstantItem(16);
                    r.RelativeItem().Column(right =>
                    {
                        right.Item().Text("Cumpărător").Bold();
                        right.Item().Text(buyer.Name).Bold().FontSize(11);
                        if (!string.IsNullOrWhiteSpace(buyer.FiscalCode) && buyer.PartnerType != 4)
                        {
                            right.Item().Text($"CUI {(buyer.VatPayer && buyer.CountryCode == "RO" && !buyer.FiscalCode!.StartsWith("RO", StringComparison.Ordinal) ? "RO" : string.Empty)}{buyer.FiscalCode}");
                        }

                        var address = Address(buyer.Address, buyer.City, buyer.CountyCode, buyer.CountryCode);
                        if (!string.IsNullOrWhiteSpace(address))
                        {
                            right.Item().Text(address);
                        }
                    });
                });
                c.Item().PaddingTop(8).Text($"{title} {(draft ? "(ciornă)" : $"seria și nr. {h.Number}")}").Bold().FontSize(14);
                if (draft)
                {
                    c.Item().Text("Ciornă: nu este document fiscal.").Italic();
                }

                var dates = $"Data emiterii: {SalesPdf.Day(h.DocDate)}";
                if (h.TaxPointDate is { } tp && tp != h.DocDate)
                {
                    dates += $" · Data livrării: {SalesPdf.Day(tp)}";
                }

                dates += $" · Scadența: {SalesPdf.Day(h.DueDate)} · Moneda: {h.CurrencyCode}";
                if (foreign)
                {
                    dates += $" · Curs BNR: {h.ExchangeRate.ToString("0.0000", SalesPdf.Ro)}{(h.ExchangeRateDate is { } rd ? " din " + SalesPdf.Day(rd) : string.Empty)}";
                }

                c.Item().Text(dates);
                var refs = new List<string>();
                if (h.CustomerOrderRef is not null)
                {
                    refs.Add($"Comanda dumneavoastră: {h.CustomerOrderRef}");
                }

                if (h.ContractRef is not null)
                {
                    refs.Add($"Contract: {h.ContractRef}");
                }

                if (h.BillingPeriodFrom is { } pf && h.BillingPeriodTo is { } pt)
                {
                    refs.Add($"Perioada: {SalesPdf.Day(pf)} – {SalesPdf.Day(pt)}");
                }

                if (refs.Count > 0)
                {
                    c.Item().Text(string.Join(" · ", refs));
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
                    foreach (var l in invoice.Lines.OrderBy(l => l.LineNo))
                    {
                        var name = l.VariantCode is null ? l.Description ?? string.Empty : $"{l.VariantCode} · {l.Description}";
                        if (l.CustomerItemCode is not null)
                        {
                            name += $" (cod client {l.CustomerItemCode})";
                        }

                        if (l.DeliveryNoteNumber is not null && l.SourceKind == SalesInvoiceLineSource.DeliveryNote && h.InternalDeliveryNoteId is null)
                        {
                            name += $" · aviz {l.DeliveryNoteNumber}";
                        }

                        if (l.AdvanceInvoiceNumber is not null)
                        {
                            name += $" · factura de avans {l.AdvanceInvoiceNumber}";
                        }

                        if (l.DiscountPct > 0)
                        {
                            name += $" · discount {SalesPdf.Qty(l.DiscountPct)}%";
                        }

                        table.Cell().Element(SalesPdf.BodyCell).Text(l.LineNo.ToString(CultureInfo.InvariantCulture));
                        table.Cell().Element(SalesPdf.BodyCell).Text(name);
                        table.Cell().Element(SalesPdf.BodyCell).Text(l.UomCode);
                        table.Cell().Element(SalesPdf.BodyCell).AlignRight().Text(SalesPdf.Qty(l.Qty));
                        table.Cell().Element(SalesPdf.BodyCell).AlignRight().Text(l.UnitPrice.ToString("0.00####", SalesPdf.Ro));
                        table.Cell().Element(SalesPdf.BodyCell).AlignRight().Text(l.VatCategoryCode == "S" ? SalesPdf.Qty(l.VatPercent) : l.VatCategoryCode);
                        table.Cell().Element(SalesPdf.BodyCell).AlignRight().Text(SalesPdf.Amount(l.NetAmount));
                        table.Cell().Element(SalesPdf.BodyCell).AlignRight().Text(SalesPdf.Amount(l.VatAmount));
                    }
                });

                if (invoice.Vat.Count > 0)
                {
                    c.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.RelativeColumn(4);
                            cols.RelativeColumn(1.6f);
                            cols.RelativeColumn(1.4f);
                        });
                        table.Header(head =>
                        {
                            head.Cell().Element(SalesPdf.HeadCell).Text("Rezumat TVA").Bold();
                            head.Cell().Element(SalesPdf.HeadCell).AlignRight().Text("Bază").Bold();
                            head.Cell().Element(SalesPdf.HeadCell).AlignRight().Text("TVA").Bold();
                        });
                        foreach (var v in invoice.Vat)
                        {
                            var label = v.VatCategoryCode == "S" ? $"Cota {SalesPdf.Qty(v.VatRate)}%" : $"Categoria {v.VatCategoryCode}";
                            if (v.ExemptionReasonText is not null)
                            {
                                label += $": {v.ExemptionReasonText}";
                            }

                            table.Cell().Element(SalesPdf.BodyCell).Text(label);
                            table.Cell().Element(SalesPdf.BodyCell).AlignRight().Text(SalesPdf.Amount(v.TaxableAmount));
                            table.Cell().Element(SalesPdf.BodyCell).AlignRight().Text(SalesPdf.Amount(v.VatAmount));
                        }
                    });
                }

                var extra = new List<(string, string)>();
                if (h.AdvanceSettledAmount != 0)
                {
                    extra.Add(("Avans regularizat", $"{SalesPdf.Amount(h.AdvanceSettledAmount)} {h.CurrencyCode}"));
                }

                extra.Add(("De plată", $"{SalesPdf.Amount(h.AmountDue)} {h.CurrencyCode}"));
                if (foreign)
                {
                    extra.Add(("Total în lei", $"{SalesPdf.Amount(h.TotalAmountRon)} RON"));
                    extra.Add(("din care TVA în lei", $"{SalesPdf.Amount(h.VatAmountRon)} RON"));
                }

                SalesPdf.Totals(c, h.NetAmount, h.VatAmount, h.TotalAmount, h.CurrencyCode, extra);
                if (invoice.DueDates.Count > 1)
                {
                    c.Item().Text("Scadențe: " + string.Join("; ", invoice.DueDates.OrderBy(d => d.Seq)
                        .Select(d => $"{SalesPdf.Day(d.DueDate)} – {SalesPdf.Amount(d.Amount)} {h.CurrencyCode}")));
                }

                if (h.VatOnCollection)
                {
                    c.Item().Text("TVA la încasare").Bold();
                }

                foreach (var text in new[] { h.LegalMentions, h.Notes })
                {
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        c.Item().Text(text);
                    }
                }

                c.Item().Text("Factura circulă fără semnătură și ștampilă (Codul fiscal, art. 319 alin. 29).").Italic().FontColor(Colors.Grey.Darken1);
            });
            SalesPdf.Footer(page, h.Number);
        })).GeneratePdf();
    }

    private static string Address(string? street, string? city, string? county, string country) =>
        string.Join(", ", new[] { street, city, county is null ? null : $"jud. {county}", country == "RO" ? null : country }
            .Where(p => !string.IsNullOrWhiteSpace(p)));
}
