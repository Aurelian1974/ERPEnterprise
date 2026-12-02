using System.Globalization;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Orders;
using QuestPDF.Fluent;
using QuestPDF.Helpers;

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

        var title = h.Revision > 0
            ? T($"COMANDA {h.Number} · Revizia {h.Revision}", $"PURCHASE ORDER {h.Number} · Revision {h.Revision}")
            : T($"COMANDA {h.Number}", $"PURCHASE ORDER {h.Number}");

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
                        right.Item().Text($"{T("Adresa de livrare", "Delivery address")}: {warehouseName ?? h.DeliveryWarehouseId.ToString(CultureInfo.InvariantCulture)}");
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
                c.Spacing(8);
                c.Item().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(24);
                        cols.RelativeColumn(2);
                        cols.RelativeColumn(4);
                        cols.RelativeColumn(2);
                        cols.ConstantColumn(40);
                        cols.RelativeColumn(1.4f);
                        cols.RelativeColumn(1.4f);
                        cols.ConstantColumn(40);
                        cols.RelativeColumn(1.6f);
                        cols.RelativeColumn(3);
                    });
                    table.Header(head =>
                    {
                        foreach (var text in new[] { "#", T("Cod", "Code"), T("Denumire", "Description"), T("Cod furnizor", "Supplier code"), T("UM", "UoM"), T("Cantitate", "Qty"),
                            T("Preț", "Price"), T("Red. %", "Disc. %"), T("Valoare", "Amount"), T("Livrări", "Deliveries") })
                        {
                            head.Cell().BorderBottom(1).Padding(2).Text(text).Bold();
                        }
                    });
                    foreach (var l in order.Lines)
                    {
                        table.Cell().Padding(2).Text(l.LineNumber.ToString(CultureInfo.InvariantCulture));
                        table.Cell().Padding(2).Text(l.VariantCode);
                        table.Cell().Padding(2).Text(l.VariantName);
                        table.Cell().Padding(2).Text(l.SupplierItemCode ?? string.Empty);
                        table.Cell().Padding(2).Text(l.UomCode);
                        table.Cell().Padding(2).AlignRight().Text(Qty(l.Qty));
                        table.Cell().Padding(2).AlignRight().Text(l.UnitPrice.ToString("0.00####", culture));
                        table.Cell().Padding(2).AlignRight().Text(l.DiscountPct == 0 ? string.Empty : Qty(l.DiscountPct));
                        table.Cell().Padding(2).AlignRight().Text(Amount(l.NetAmount));
                        table.Cell().Padding(2).Text(string.Join("; ", l.Schedules.Select(s => $"{Day(s.RequestedDate)}: {Qty(s.Qty)}")));
                    }
                });
                c.Item().AlignRight().Column(totals =>
                {
                    totals.Item().Text($"{T("Valoare fără TVA", "Net amount")}: {Amount(h.NetAmount)} {h.CurrencyCode}");
                    totals.Item().Text($"{T("TVA", "VAT")}: {Amount(h.VatAmount)} {h.CurrencyCode}");
                    totals.Item().Text($"{T("Total", "Total")}: {Amount(h.TotalAmount)} {h.CurrencyCode}").Bold();
                });
                c.Item().Text($"{T("Termen de plată", "Payment terms")}: {h.PaymentTermDays} {T("zile", "days")}"
                    + (h.AdvancePct > 0 ? $" · {T("Avans", "Advance")}: {Qty(h.AdvancePct)}%" : string.Empty)
                    + (h.Incoterm is null ? string.Empty : $" · Incoterm: {h.Incoterm}{(h.IncotermPlace is null ? string.Empty : " " + h.IncotermPlace)}"));
                if (!string.IsNullOrWhiteSpace(h.NoteToSupplier))
                {
                    c.Item().Text($"{T("Observații", "Notes")}: {h.NoteToSupplier}");
                }

                c.Item().PaddingTop(6).Text(T("Vă rugăm să confirmați comanda, cantitățile și datele de livrare.", "Please confirm the order, the quantities and the delivery dates.")).Italic();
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
