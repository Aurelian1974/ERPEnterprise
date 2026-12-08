using System.Globalization;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Orders;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Erp.Purchasing.Infrastructure.Orders;

/// <summary>
/// PDF-ul comenzii la furnizor (02.04, A3 4.3): numarul si revizia, datele firmei si ale furnizorului, adresa de livrare (gestiunea), liniile cu codul nostru si al
/// furnizorului, cantitatea, UM-ul, pretul, reducerea, datele livrarilor, valorile, termenul de plata, Incoterm-ul si nota catre furnizor. Limba comenzii: ro sau en.
/// QuestPDF; licenta se configureaza la pornirea gazdei (Erp.Pdf).
/// </summary>
public sealed class PurchaseOrderPrinter : IPurchaseOrderPrinter
{
    public byte[] Print(PurchaseOrderDetail order, CompanySnapshotDto company, string? warehouseName)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(company);
        var h = order.Header;
        var en = h.Language == "en";
        var culture = CultureInfo.GetCultureInfo(en ? "en-GB" : "ro-RO");
        string Amount(decimal value) => value.ToString("N2", culture);
        string Qty(decimal value) => value.ToString("0.######", culture);
        string Day(DateOnly value) => value.ToString("dd.MM.yyyy", culture);
        string T(string ro, string english) => en ? english : ro;

        // Ciorna (listata inainte de numerotare) nu are numar: titlul o spune.
        var number = h.Number ?? T("(ciornă)", "(draft)");
        var title = h.Revision > 0
            ? T($"COMANDA {number} · Revizia {h.Revision}", $"PURCHASE ORDER {number} · Revision {h.Revision}")
            : T($"COMANDA {number}", $"PURCHASE ORDER {number}");

        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4.Landscape());
            page.Margin(30);
            page.DefaultTextStyle(t => t.FontSize(9));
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
                        right.Item().Text(T("Furnizor", "Supplier")).Bold();
                        right.Item().Text(h.PartnerName);
                        right.Item().Text($"{T("Adresa de livrare", "Delivery address")}: {warehouseName ?? $"{company.Address}, {company.City}"}");
                    });
                });
                c.Item().PaddingTop(8).Text(title).Bold().FontSize(14);
                c.Item().Text($"{T("Data", "Date")}: {Day(h.DocDate)} · {T("Moneda", "Currency")}: {h.CurrencyCode} · {T("Achizitor", "Buyer")}: {h.BuyerName}");
                if (h.Revision > 0)
                {
                    c.Item().Text(T($"Revizia {h.Revision} înlocuiește revizia {h.Revision - 1}.", $"Revision {h.Revision} replaces revision {h.Revision - 1}.")).Italic();
                }
            });
            page.Content().PaddingTop(10).Column(c =>
            {
                c.Spacing(10);
                // Coloana „Cod furnizor” apare numai daca vreo linie are cod; la fel reducerea. Altfel ar ocupa loc gol.
                var showSupplierCode = order.Lines.Any(l => !string.IsNullOrWhiteSpace(l.SupplierItemCode));
                var showDiscount = order.Lines.Any(l => l.DiscountPct != 0);
                c.Item().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(24);
                        cols.RelativeColumn(2);
                        cols.RelativeColumn(4);
                        if (showSupplierCode)
                        {
                            cols.RelativeColumn(2);
                        }

                        cols.ConstantColumn(36);
                        cols.RelativeColumn(1.3f);
                        cols.RelativeColumn(1.4f);
                        if (showDiscount)
                        {
                            cols.ConstantColumn(44);
                        }

                        cols.RelativeColumn(1.6f);
                        cols.RelativeColumn(3);
                    });
                    Func<IContainer, IContainer> HeadCell = x => x.Background(Colors.Grey.Lighten3).BorderBottom(1).PaddingVertical(4).PaddingHorizontal(4);
                    Func<IContainer, IContainer> BodyCell = x => x.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).PaddingVertical(4).PaddingHorizontal(4);
                    table.Header(head =>
                    {
                        head.Cell().Element(HeadCell).Text("#").Bold();
                        head.Cell().Element(HeadCell).Text(T("Cod", "Code")).Bold();
                        head.Cell().Element(HeadCell).Text(T("Denumire", "Description")).Bold();
                        if (showSupplierCode)
                        {
                            head.Cell().Element(HeadCell).Text(T("Cod furnizor", "Supplier code")).Bold();
                        }

                        head.Cell().Element(HeadCell).Text(T("UM", "UoM")).Bold();
                        head.Cell().Element(HeadCell).AlignRight().Text(T("Cantitate", "Qty")).Bold();
                        head.Cell().Element(HeadCell).AlignRight().Text(T("Preț", "Price")).Bold();
                        if (showDiscount)
                        {
                            head.Cell().Element(HeadCell).AlignRight().Text(T("Red. %", "Disc. %")).Bold();
                        }

                        head.Cell().Element(HeadCell).AlignRight().Text(T("Valoare", "Amount")).Bold();
                        head.Cell().Element(HeadCell).PaddingLeft(10).Text(T("Livrări (data: cantitate)", "Deliveries (date: qty)")).Bold();
                    });
                    foreach (var l in order.Lines)
                    {
                        table.Cell().Element(BodyCell).Text(l.LineNumber.ToString(CultureInfo.InvariantCulture));
                        table.Cell().Element(BodyCell).Text(l.VariantCode);
                        table.Cell().Element(BodyCell).Text(l.VariantName);
                        if (showSupplierCode)
                        {
                            table.Cell().Element(BodyCell).Text(l.SupplierItemCode ?? string.Empty);
                        }

                        table.Cell().Element(BodyCell).Text(l.UomCode);
                        table.Cell().Element(BodyCell).AlignRight().Text(Qty(l.Qty));
                        table.Cell().Element(BodyCell).AlignRight().Text(l.UnitPrice.ToString("0.00####", culture));
                        if (showDiscount)
                        {
                            table.Cell().Element(BodyCell).AlignRight().Text(l.DiscountPct == 0 ? string.Empty : Qty(l.DiscountPct));
                        }

                        table.Cell().Element(BodyCell).AlignRight().Text(Amount(l.NetAmount));
                        table.Cell().Element(BodyCell).PaddingLeft(10).Column(d =>
                        {
                            foreach (var sch in l.Schedules)
                            {
                                d.Item().Text($"{Day(sch.RequestedDate)}: {Qty(sch.Qty)} {l.UomCode}");
                            }
                        });
                    }
                });
                c.Item().AlignRight().Width(230).Table(totals =>
                {
                    totals.ColumnsDefinition(cols =>
                    {
                        cols.RelativeColumn();
                        cols.ConstantColumn(100);
                    });
                    totals.Cell().PaddingVertical(2).Text(T("Valoare fără TVA", "Net amount"));
                    totals.Cell().PaddingVertical(2).AlignRight().Text($"{Amount(h.NetAmount)} {h.CurrencyCode}");
                    totals.Cell().PaddingVertical(2).Text(T("TVA", "VAT"));
                    totals.Cell().PaddingVertical(2).AlignRight().Text($"{Amount(h.VatAmount)} {h.CurrencyCode}");
                    totals.Cell().BorderTop(1).PaddingVertical(3).Text(T("Total", "Total")).Bold().FontSize(10);
                    totals.Cell().BorderTop(1).PaddingVertical(3).AlignRight().Text($"{Amount(h.TotalAmount)} {h.CurrencyCode}").Bold().FontSize(10);
                });
                c.Item().Column(terms =>
                {
                    terms.Spacing(2);
                    terms.Item().Text(T("Condiții", "Terms")).Bold();
                    terms.Item().Text(x =>
                    {
                        x.Span($"{T("Termen de plată", "Payment terms")}: ").SemiBold();
                        x.Span($"{h.PaymentTermDays} {T("zile", "days")}");
                        if (h.AdvancePct > 0)
                        {
                            x.Span($"  ·  {T("Avans", "Advance")}: ").SemiBold();
                            x.Span($"{Qty(h.AdvancePct)}%");
                        }

                        if (h.Incoterm is not null)
                        {
                            x.Span("  ·  Incoterm: ").SemiBold();
                            x.Span($"{h.Incoterm}{(h.IncotermPlace is null ? string.Empty : " " + h.IncotermPlace)}");
                        }
                    });
                    terms.Item().Text(x =>
                    {
                        x.Span($"{T("Livrare la", "Deliver to")}: ").SemiBold();
                        x.Span(warehouseName ?? company.Name);
                        x.Span($"  ·  {T("Data cerută", "Requested date")}: ").SemiBold();
                        x.Span(Day(h.RequestedDate));
                        x.Span($"  ·  {T("Data de livrare", "Delivery date")}: ").SemiBold();
                        x.Span(Day(h.DeliveryDate));
                    });
                    if (!string.IsNullOrWhiteSpace(h.NoteToSupplier))
                    {
                        terms.Item().Text(x =>
                        {
                            x.Span($"{T("Observații", "Notes")}: ").SemiBold();
                            x.Span(h.NoteToSupplier);
                        });
                    }
                });

                c.Item().PaddingTop(4).Text(T("Vă rugăm să confirmați comanda, cantitățile, prețurile și datele de livrare.", "Please confirm the order, the quantities, the prices and the delivery dates.")).Italic();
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
