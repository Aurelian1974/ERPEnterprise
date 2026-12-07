using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Application.Treasury;
using Erp.Finance.Domain.Treasury;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Erp.Finance.Infrastructure.Treasury;

/// <summary>
/// Registrul de casa tiparit (02.02, F1 3.4, 7; OMFP 2634/2015): pe fiecare zi cu activitate, soldul din ziua precedenta, documentele validate in ordinea
/// validarii (numar, explicatii, incasari, plati, sold dupa fiecare), totalurile zilei, soldul final si paginile registrului cand ziua e inchisa;
/// la sfarsit locul pentru semnatura casierului. QuestPDF, licenta din configurarea instalarii.
/// </summary>
public sealed class CashRegisterPrinter : ICashRegisterPrinter
{
    private static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");

    public byte[] Print(CashRegisterDto register, TreasuryAccountDetailDto account, CompanySnapshotDto company)
    {
        ArgumentNullException.ThrowIfNull(register);
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(company);
        static string Amount(string? value) => value is null ? string.Empty : decimal.Parse(value, CultureInfo.InvariantCulture).ToString("N2", Romanian);
        static string Date(DateOnly day) => day.ToString("dd.MM.yyyy", Romanian);
        var days = register.Days.OrderBy(d => d.Day).ToList();

        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(32);
            page.DefaultTextStyle(t => t.FontSize(9));
            page.Header().Column(c =>
            {
                c.Item().Text(company.Name).Bold().FontSize(11);
                c.Item().Text($"CUI {company.FiscalCode} · {company.TradeRegisterNo} · {company.Address}, {company.City}");
                c.Item().PaddingTop(10).AlignCenter().Text("REGISTRU DE CASĂ").Bold().FontSize(14);
                c.Item().AlignCenter().Text($"{account.Name} ({account.Code}) · {account.CurrencyCode} · {Date(register.From)} – {Date(register.To)}");
            });
            page.Content().PaddingTop(10).Column(c =>
            {
                c.Spacing(12);
                if (days.Count == 0)
                {
                    c.Item().Text("Nicio zi cu activitate în intervalul ales.");
                }

                foreach (var day in days)
                {
                    var entries = register.Entries.Where(e => e.Day == day.Day).ToList();
                    c.Item().ShowEntire().Column(d =>
                    {
                        var status = day.IsClosed ? $"închisă, pagini {day.FirstPageNo}–{day.LastPageNo}" : "deschisă";
                        d.Item().Text($"Ziua {Date(day.Day)} ({status})").Bold();
                        d.Item().Table(table =>
                        {
                            table.ColumnsDefinition(cols =>
                            {
                                cols.ConstantColumn(24); cols.RelativeColumn(2); cols.RelativeColumn(5); cols.RelativeColumn(2); cols.RelativeColumn(2); cols.RelativeColumn(2);
                            });
                            table.Header(h =>
                            {
                                foreach (var head in new[] { "Nr.", "Act de casă", "Explicații", "Încasări", "Plăți", "Sold" })
                                {
                                    h.Cell().BorderBottom(1).Padding(2).Text(head).Bold();
                                }
                            });
                            table.Cell().ColumnSpan(5).Padding(2).Text("Sold din ziua precedentă");
                            table.Cell().Padding(2).AlignRight().Text(Amount(day.OpeningBalance));
                            for (var i = 0; i < entries.Count; i++)
                            {
                                var e = entries[i];
                                table.Cell().Padding(2).Text((i + 1).ToString(Romanian));
                                table.Cell().Padding(2).Text($"{e.Number ?? string.Empty}{(e.IsReversal ? " (storno)" : string.Empty)}");
                                table.Cell().Padding(2).Text(string.Join(" · ", new[] { e.PersonName, e.Description }.Where(s => !string.IsNullOrWhiteSpace(s))));
                                table.Cell().Padding(2).AlignRight().Text(Amount(e.CashIn));
                                table.Cell().Padding(2).AlignRight().Text(Amount(e.CashOut));
                                table.Cell().Padding(2).AlignRight().Text(Amount(e.Balance));
                            }

                            table.Cell().ColumnSpan(3).BorderTop(1).Padding(2).Text("Total zi").Bold();
                            table.Cell().BorderTop(1).Padding(2).AlignRight().Text(Amount(day.TotalIn)).Bold();
                            table.Cell().BorderTop(1).Padding(2).AlignRight().Text(Amount(day.TotalOut)).Bold();
                            table.Cell().BorderTop(1).Padding(2).AlignRight().Text(Amount(day.ClosingBalance)).Bold();
                        });
                    });
                }

                c.Item().PaddingTop(20).Column(s => { s.Item().Text("Casier").Bold(); s.Item().PaddingTop(24).Text("Semnătura"); });
            });
            page.Footer().AlignRight().Text(t => { t.Span("Pagina "); t.CurrentPageNumber(); t.Span(" din "); t.TotalPages(); });
        })).GeneratePdf();
    }
}
