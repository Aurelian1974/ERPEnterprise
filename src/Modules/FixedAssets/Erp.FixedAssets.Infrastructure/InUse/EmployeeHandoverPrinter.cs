using System.Globalization;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.InUse;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Erp.FixedAssets.Infrastructure.InUse;

/// <summary>
/// Fisa de predare la plecare (02.15 M6 3.5, 4.3; pasul M6.6), cu QuestPDF: firma, numarul si data, persoana, data plecarii si succesorul; pozitiile
/// (mijloace fixe si obiecte de inventar) cu rezolvarea si documentul; suma de retinut si semnaturile persoanei si ale administratorului.
/// </summary>
public sealed class EmployeeHandoverPrinter : IEmployeeHandoverPrinter
{
    private static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");

    private static readonly string[] Resolutions = ["—", "Predat succesorului", "Restituit", "Rămâne pe locație", "Lipsă", "Casat"];

    public byte[] Print(EmployeeHandoverData handover, CompanySnapshotDto company)
    {
        ArgumentNullException.ThrowIfNull(handover);
        ArgumentNullException.ThrowIfNull(company);

        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(36);
            page.DefaultTextStyle(t => t.FontSize(9));
            page.Header().Column(c =>
            {
                c.Item().Text(company.Name).Bold().FontSize(12);
                c.Item().Text($"CUI {company.FiscalCode} · {company.TradeRegisterNo} · {company.Address}, {company.City}");
                c.Item().PaddingTop(14).AlignCenter().Text("FIȘA DE PREDARE A BUNURILOR LA PLECARE").Bold().FontSize(13);
                c.Item().AlignCenter().Text($"nr. {handover.Number} din {Day(handover.OpenedOn)}{(handover.Status == 9 ? " · ANULATĂ" : string.Empty)}");
            });
            page.Content().PaddingTop(14).Column(c =>
            {
                c.Spacing(8);
                c.Item().Text($"Persoana: {handover.EmployeeName} · data plecării: {Day(handover.LeaveDate)}"
                    + (handover.SuccessorName is null ? string.Empty : $" · succesor: {handover.SuccessorName}"));
                c.Item().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(24);
                        cols.ConstantColumn(28);
                        cols.RelativeColumn(2);
                        cols.RelativeColumn(4);
                        cols.ConstantColumn(40);
                        cols.RelativeColumn(2);
                        cols.RelativeColumn(3);
                        cols.RelativeColumn(2);
                    });
                    foreach (var head in new[] { "Nr.", "Fel", "Cod / nr.", "Denumirea", "Cant.", "Valoare", "Rezolvarea", "Documentul" })
                    {
                        table.Cell().Border(0.5f).Background(Colors.Grey.Lighten3).Padding(3).Text(head).Bold().FontSize(8);
                    }

                    var i = 0;
                    foreach (var item in handover.Items)
                    {
                        Cell(table, (++i).ToString(CultureInfo.InvariantCulture));
                        Cell(table, item.Kind);
                        Cell(table, item.Code ?? string.Empty);
                        Cell(table, item.Name);
                        Cell(table, item.Quantity.ToString("0.######", Romanian), right: true);
                        Cell(table, item.Value.ToString("N2", Romanian), right: true);
                        Cell(table, Resolutions[item.Resolution ?? 0]);
                        Cell(table, $"{item.DocumentTransactionCode} {item.DocumentNumber}".Trim());
                    }
                });
                c.Item().AlignRight().Text(handover.ChargeTotal is { } charge
                    ? $"Suma de reținut: {charge.ToString("N2", Romanian)} lei"
                    : "Suma de reținut se stabilește la închidere.").Bold();
                c.Item().PaddingTop(24).Row(r =>
                {
                    foreach (var role in new[] { "Predat (persoana care pleacă)", "Primit (administratorul de patrimoniu)" })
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

    private static void Cell(TableDescriptor table, string text, bool right = false)
    {
        var cell = table.Cell().Border(0.5f).Padding(3);
        (right ? cell.AlignRight() : cell).Text(text);
    }

    private static string Day(DateOnly d) => d.ToString("dd.MM.yyyy", Romanian);
}
