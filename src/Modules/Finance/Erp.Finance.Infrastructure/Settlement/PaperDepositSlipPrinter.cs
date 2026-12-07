using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Application.Settlement;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Erp.Finance.Infrastructure.Settlement;

/// <summary>
/// Borderoul de depunere a efectelor comerciale primite (02.02, F3 4.5 pasul 2): firma, contul si data depunerii, efectele (serie, numar, emitent, scadenta,
/// suma), totalul pe moneda si locul pentru semnatura. QuestPDF, licenta din configurarea instalarii.
/// </summary>
public sealed class PaperDepositSlipPrinter : IPaperDepositSlipPrinter
{
    private static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");

    public byte[] Print(IReadOnlyList<CommercialPaperDetailDto> papers, CompanySnapshotDto company, DateOnly date)
    {
        ArgumentNullException.ThrowIfNull(papers);
        ArgumentNullException.ThrowIfNull(company);
        static string Amount(decimal value) => value.ToString("N2", Romanian);
        static decimal Parse(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);
        var account = papers.Select(p => p.TreasuryAccountCode).FirstOrDefault(c => c is not null) ?? string.Empty;
        var totals = papers.GroupBy(p => p.CurrencyCode, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => (Currency: g.Key, Total: g.Sum(p => Parse(p.Amount)))).ToList();

        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(36);
            page.DefaultTextStyle(t => t.FontSize(10));
            page.Header().Column(c =>
            {
                c.Item().Text(company.Name).Bold().FontSize(12);
                c.Item().Text($"CUI {company.FiscalCode} · {company.TradeRegisterNo} · {company.Address}, {company.City}");
                c.Item().PaddingTop(16).AlignCenter().Text("BORDEROU DE DEPUNERE A EFECTELOR COMERCIALE").Bold().FontSize(14);
                c.Item().AlignCenter().Text($"în contul {account}, la data de {date.ToString("dd.MM.yyyy", Romanian)}");
            });
            page.Content().PaddingTop(16).Column(c =>
            {
                c.Spacing(10);
                c.Item().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(24); cols.RelativeColumn(1); cols.RelativeColumn(2); cols.RelativeColumn(3); cols.RelativeColumn(1.5f); cols.RelativeColumn(2);
                    });
                    table.Header(h =>
                    {
                        foreach (var head in new[] { "Nr.", "Tip", "Serie și număr", "Emitent", "Scadență", "Suma" })
                        {
                            h.Cell().BorderBottom(1).Padding(3).Text(head).Bold();
                        }
                    });
                    for (var i = 0; i < papers.Count; i++)
                    {
                        var p = papers[i];
                        table.Cell().Padding(3).Text((i + 1).ToString(Romanian));
                        table.Cell().Padding(3).Text(p.Kind == PaperKind.Cheque ? "CEC" : "Bilet la ordin");
                        table.Cell().Padding(3).Text($"{p.Series} {p.Number}");
                        table.Cell().Padding(3).Text(p.PartnerName);
                        table.Cell().Padding(3).Text(p.MaturityDate.ToString("dd.MM.yyyy", Romanian));
                        table.Cell().Padding(3).AlignRight().Text($"{Amount(Parse(p.Amount))} {p.CurrencyCode}");
                    }
                });
                c.Item().Text($"Total: {papers.Count.ToString(Romanian)} efecte").Bold();
                foreach (var (currency, total) in totals)
                {
                    c.Item().Text($"{Amount(total)} {currency}").Bold();
                }

                c.Item().PaddingTop(30).Column(s => { s.Item().Text("Întocmit").Bold(); s.Item().PaddingTop(30).Text("Semnătura și ștampila"); });
            });
            page.Footer().AlignRight().Text(t => { t.Span("Pagina "); t.CurrentPageNumber(); t.Span(" din "); t.TotalPages(); });
        })).GeneratePdf();
    }
}
