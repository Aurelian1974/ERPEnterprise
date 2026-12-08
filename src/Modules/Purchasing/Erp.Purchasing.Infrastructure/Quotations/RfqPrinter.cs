using System.Globalization;
using Erp.Purchasing.Application.Quotations;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Erp.Purchasing.Infrastructure.Quotations;

/// <summary>
/// PDF-ul cererii de oferta pentru un furnizor (02.04, A2 3.4 „Trimiterea”): numarul si data, firma, furnizorul, termenul de raspuns, livrarea si Incoterm-ul,
/// liniile cu codul nostru si, cand exista, codul si denumirea furnizorului din catalog (A1 3.5), cantitatea, UM-ul, data necesara si specificatia; mesajul catre
/// furnizori. Fara preturi: le completeaza furnizorul in Excelul de raspuns. QuestPDF; licenta se configureaza la pornirea gazdei (Erp.Pdf).
/// </summary>
public sealed class RfqPrinter : IRfqPrinter
{
    public byte[] Print(RfqPdfData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var sheet = data.Sheet;
        var en = sheet.Language == "en";
        var culture = CultureInfo.GetCultureInfo(en ? "en-GB" : "ro-RO");
        string Qty(decimal value) => value.ToString("0.######", culture);
        string Day(DateOnly value) => value.ToString("dd.MM.yyyy", culture);
        string T(string ro, string english) => en ? english : ro;
        var company = data.Company;

        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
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
                        right.Item().Text(T("Către", "To")).Bold();
                        right.Item().Text(sheet.SupplierName);
                    });
                });
                c.Item().PaddingTop(8).Text(T($"CERERE DE OFERTĂ {sheet.RfqNumber}", $"REQUEST FOR QUOTATION {sheet.RfqNumber}")).Bold().FontSize(14);
                c.Item().Text($"{T("Data", "Date")}: {Day(data.DocDate)} · {T("Răspuns până la", "Reply by")}: {Day(sheet.ResponseDueAt)}"
                    + (sheet.CurrencyCode is null ? string.Empty : $" · {T("Moneda", "Currency")}: {sheet.CurrencyCode}")
                    + (data.BuyerName is null ? string.Empty : $" · {T("Achizitor", "Buyer")}: {data.BuyerName}"));
                var delivery = new[]
                {
                    data.DeliveryPlace is null ? null : $"{T("Livrare la", "Deliver to")}: {data.DeliveryPlace}",
                    data.DeliveryDate is DateOnly date ? $"{T("Data livrării", "Delivery date")}: {Day(date)}" : null,
                    data.Incoterm is null ? null : $"Incoterm: {data.Incoterm}",
                }.Where(x => x is not null);
                var deliveryText = string.Join(" · ", delivery);
                if (deliveryText.Length > 0)
                {
                    c.Item().Text(deliveryText);
                }
            });
            page.Content().PaddingTop(10).Column(c =>
            {
                c.Spacing(10);
                // Codul si denumirea furnizorului apar doar cand vreo linie le are din catalog; altfel coloana ar fi goala.
                var showSupplierCode = sheet.Lines.Any(l => !string.IsNullOrWhiteSpace(l.SupplierCode));
                c.Item().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(24);
                        cols.RelativeColumn(2);
                        if (showSupplierCode)
                        {
                            cols.RelativeColumn(2);
                        }

                        cols.RelativeColumn(5);
                        cols.ConstantColumn(36);
                        cols.RelativeColumn(1.4f);
                        cols.RelativeColumn(1.6f);
                    });
                    Func<IContainer, IContainer> HeadCell = x => x.Background(Colors.Grey.Lighten3).BorderBottom(1).PaddingVertical(4).PaddingHorizontal(4);
                    Func<IContainer, IContainer> BodyCell = x => x.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).PaddingVertical(4).PaddingHorizontal(4);
                    table.Header(head =>
                    {
                        head.Cell().Element(HeadCell).Text("#").Bold();
                        head.Cell().Element(HeadCell).Text(T("Cod", "Code")).Bold();
                        if (showSupplierCode)
                        {
                            head.Cell().Element(HeadCell).Text(T("Codul dvs.", "Your code")).Bold();
                        }

                        head.Cell().Element(HeadCell).Text(T("Denumire / specificație", "Description / specification")).Bold();
                        head.Cell().Element(HeadCell).Text(T("UM", "UoM")).Bold();
                        head.Cell().Element(HeadCell).AlignRight().Text(T("Cantitate", "Qty")).Bold();
                        head.Cell().Element(HeadCell).AlignRight().Text(T("Necesar la", "Needed by")).Bold();
                    });
                    foreach (var l in sheet.Lines)
                    {
                        table.Cell().Element(BodyCell).Text(l.LineNumber.ToString(CultureInfo.InvariantCulture));
                        table.Cell().Element(BodyCell).Text(l.VariantCode ?? "—");
                        if (showSupplierCode)
                        {
                            table.Cell().Element(BodyCell).Text(l.SupplierCode ?? string.Empty);
                        }

                        table.Cell().Element(BodyCell).Column(cell =>
                        {
                            cell.Item().Text(l.Name);
                            if (!string.IsNullOrWhiteSpace(l.Specification))
                            {
                                cell.Item().Text(l.Specification).Italic().FontColor(Colors.Grey.Darken2);
                            }
                        });
                        table.Cell().Element(BodyCell).Text(l.UomCode);
                        table.Cell().Element(BodyCell).AlignRight().Text(Qty(l.Qty));
                        table.Cell().Element(BodyCell).AlignRight().Text(l.NeededBy is DateOnly needed ? Day(needed) : "—");
                    }
                });
                if (!string.IsNullOrWhiteSpace(data.Message))
                {
                    c.Item().Text(data.Message);
                }

                c.Item().Text(T(
                    "Vă rugăm să completați prețurile, reducerile, cantitățile minime și termenele de livrare în fișierul Excel atașat și să ni-l trimiteți până la termenul de răspuns.",
                    "Please fill in prices, discounts, minimum quantities and lead times in the attached Excel file and send it back by the reply date.")).Italic();
            });
            page.Footer().AlignCenter().Text(x =>
            {
                x.Span($"{sheet.RfqNumber} · ");
                x.CurrentPageNumber();
                x.Span(" / ");
                x.TotalPages();
            });
        })).GeneratePdf();
    }
}
