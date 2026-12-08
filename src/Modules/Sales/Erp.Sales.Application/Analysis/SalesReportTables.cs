using System.Globalization;
using System.Text.Json;
using Erp.Core.Contracts;
using MediatR;

namespace Erp.Sales.Application.Analysis;

// Vanzari V7 (02.03, V7 2; Nucleu 3.5, A4.3): rapoartele V7 ca tabele ale motorului comun, pentru trimiterea programata pe email. Fiecare tabel se
// construieste trimitand query-ul raportului prin MediatR, deci in contextul destinatarului: drepturile, vizibilitatea pe portofoliu (V7-A10) si dreptul
// de marja se aplica lui.

/// <summary>Codurile vizualizarilor salvate ale rapoartelor V7 care se pot programa; tehnice, comparate exact.</summary>
public static class SalesReportCodes
{
    public const string Margin = "sales.Margin";
    public const string ServiceLevel = "sales.ServiceLevel";
    public const string OrderBook = "sales.OrderBook";
    public const string DeliveredNotInvoiced = "sales.DeliveredNotInvoiced";
    public const string CustomerAbc = "sales.CustomerAbc";
    public const string CustomerActivity = "sales.CustomerActivity";

    public static readonly IReadOnlyList<string> All = [Margin, ServiceLevel, OrderBook, DeliveredNotInvoiced, CustomerAbc, CustomerActivity];

    /// <summary>
    /// Perioada unei rulari fara ecran: vanzarile si nivelul de servire, de la inceputul lunii de ieri pana azi (pe 1 ale lunii, toata luna trecuta);
    /// clientii ABC si activitatea, ultimele 12 luni.
    /// </summary>
    public static (DateOnly From, DateOnly To) Period(string code, DateOnly today)
    {
        if (code is CustomerAbc or CustomerActivity)
        {
            return (new DateOnly(today.Year, today.Month, 1).AddMonths(-11), today);
        }

        var yesterday = today.AddDays(-1);
        return (new DateOnly(yesterday.Year, yesterday.Month, 1), today);
    }

    /// <summary>Gruparea salvata a raportului de vanzari si marja (1–7); lipsa sau necunoscuta inseamna pe agent.</summary>
    public static byte GroupBy(string? filtersJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(filtersJson ?? "{}");
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("groupBy", out var g)
                && g.ValueKind == JsonValueKind.Number && g.TryGetByte(out var value) && value is >= 1 and <= 7 ? value : (byte)1;
        }
        catch (JsonException)
        {
            return 1;
        }
    }
}

/// <summary>Tabelul unui raport V7 pentru exportul si trimiterea programata; drepturile raportului se verifica la construire.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReportView)]
public sealed record GetSalesReportTable(string Code, string? FiltersJson, DateOnly Today) : IQuery<ReportTable>;

internal sealed class GetSalesReportTableHandler(ISender sender) : IQueryHandler<GetSalesReportTable, ReportTable>
{
    private static readonly CultureInfo Ro = CultureInfo.GetCultureInfo("ro-RO");
    private static readonly string[] GroupNames = ["Agent", "Client", "Grupă de articole", "Articol", "Canal", "Zonă", "Lună"];

    public async Task<ReportTable> Handle(GetSalesReportTable request, CancellationToken cancellationToken)
    {
        var (from, to) = SalesReportCodes.Period(request.Code, request.Today);
        var period = $"Perioada: {from:dd.MM.yyyy} – {to:dd.MM.yyyy}";
        switch (request.Code)
        {
            case SalesReportCodes.Margin:
                {
                    var groupBy = SalesReportCodes.GroupBy(request.FiltersJson);
                    var r = await sender.Send(new GetSalesMargin(from, to, groupBy), cancellationToken).ConfigureAwait(false);
                    var columns = new List<ReportColumn> { new("Name", GroupNames[groupBy - 1]), new("Qty", "Cantitate", true), new("Net", "Vânzare netă", true) };
                    if (r.ShowsMargin)
                    {
                        columns.AddRange([new("Cost", "Cost", true), new("Margin", "Marjă", true), new("MarginPct", "Marjă %", true)]);
                    }

                    columns.Add(new("Collected", "Încasat", true));
                    var rows = r.Rows.Append(r.Total with { Name = "Total" }).Select(x =>
                    {
                        var values = new List<string?> { x.Name ?? "—", Num(x.QtyBase), Money(x.NetAmountRon) };
                        if (r.ShowsMargin)
                        {
                            values.AddRange([Money(x.CostAmountRon), Money(x.MarginRon), Money(x.MarginPct)]);
                        }

                        values.Add(Money(x.CollectedAmountRon));
                        return (IReadOnlyList<string?>)values;
                    }).ToList();
                    return new ReportTable("Vânzări și marjă", "Vânzări și marjă", columns, rows, [period, $"Grupare: {GroupNames[groupBy - 1]}"]);
                }

            case SalesReportCodes.ServiceLevel:
                {
                    var r = await sender.Send(new GetServiceLevel(from, to), cancellationToken).ConfigureAwait(false);
                    return new ReportTable("Nivelul de servire", "Nivel de servire",
                        [new("Customer", "Client"), new("Lines", "Linii", true), new("Otif", "OTIF %", true), new("Fill", "Umplere %", true)],
                        [.. r.Customers.Select(c => (IReadOnlyList<string?>)[c.PartnerName, c.Lines.ToString(Ro), Money(c.OtifPct), Money(c.FillRatePct)])],
                        [period, $"Total: {r.Lines} linii, OTIF {Money(r.OtifPct)} %, umplere {Money(r.FillRatePct)} %, vânzări pierdute {Money(r.LostAmountRon)} lei"]);
                }

            case SalesReportCodes.OrderBook:
                {
                    var r = await sender.Send(new GetOrderBook(), cancellationToken).ConfigureAwait(false);
                    return new ReportTable("Comenzi deschise", "Comenzi deschise",
                        [new("Order", "Comandă"), new("Date", "Data"), new("Customer", "Client"), new("Agent", "Agent"), new("Lines", "Linii deschise", true),
                            new("Open", "Valoare deschisă", true), new("Next", "Următoarea livrare"), new("State", "Stare")],
                        [.. r.Rows.Select(o => (IReadOnlyList<string?>)[o.Number, Day(o.DocDate), o.PartnerName, o.AgentName, o.OpenLines.ToString(Ro),
                            Money(o.OpenAmountRon), Day(o.NextDate), OrderState(o)])],
                        [$"La data: {request.Today:dd.MM.yyyy}", $"Total deschis: {Money(r.OpenAmountRon)} lei"]);
                }

            case SalesReportCodes.DeliveredNotInvoiced:
                {
                    var r = await sender.Send(new GetDeliveredNotInvoiced(), cancellationToken).ConfigureAwait(false);
                    return new ReportTable("Livrat nefacturat", "Livrat nefacturat",
                        [new("Note", "Aviz"), new("Date", "Data"), new("Customer", "Client"), new("Age", "Vechime (zile)", true), new("Net", "Valoare netă", true),
                            new("Deadline", "Termen legal")],
                        [.. r.Rows.Select(n => (IReadOnlyList<string?>)[n.Number, Day(n.DocDate), n.PartnerName, n.AgeDays.ToString(Ro), Money(n.NetAmountRon),
                            Day(n.LegalDeadline)])],
                        [$"La data: {request.Today:dd.MM.yyyy}", $"Total: {Money(r.NetAmountRon)} lei"]);
                }

            case SalesReportCodes.CustomerAbc:
                {
                    var r = await sender.Send(new GetCustomerAbc(from, to), cancellationToken).ConfigureAwait(false);
                    return new ReportTable("Clienți ABC", "Clienți ABC",
                        [new("Customer", "Client"), new("Class", "Clasa"), new("Net", "Vânzare netă", true), new("Share", "Pondere %", true),
                            new("Cumulative", "Cumulat %", true)],
                        [.. r.Rows.Select(c => (IReadOnlyList<string?>)[c.PartnerName, c.Class, Money(c.NetAmountRon), Money(c.SharePct), Money(c.CumulativePct)])],
                        [period, $"Praguri: A {Money(r.ClassAPct)} %, B {Money(r.ClassBPct)} %"]);
                }

            case SalesReportCodes.CustomerActivity:
                {
                    var r = await sender.Send(new GetCustomerActivity(from, to), cancellationToken).ConfigureAwait(false);
                    return new ReportTable("Clienți inactivi și în scădere", "Activitatea clienților",
                        [new("Customer", "Client"), new("LastOrder", "Ultima comandă"), new("LastInvoice", "Ultima factură"), new("Days", "Zile fără comandă", true),
                            new("Net", "Vânzare netă", true), new("Prev", "Anul trecut", true), new("Change", "Variație %", true), new("State", "Stare")],
                        [.. r.Rows.Select(c => (IReadOnlyList<string?>)[c.PartnerName, Day(c.LastOrderDate), Day(c.LastInvoiceDate), c.DaysInactive?.ToString(Ro),
                            Money(c.NetAmountRon), Money(c.PrevNetAmountRon), Money(c.ChangePct),
                            c.IsInactive ? "Inactiv" : c.IsDeclining ? "În scădere" : null])],
                        [period, $"Inactiv după {r.InactiveCustomerDays} zile; în scădere de la {Money(r.DecliningCustomerPct)} %"]);
                }

            default:
                throw new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["code"] = ["Raportul nu se poate programa."] });
        }
    }

    private static string OrderState(OrderBookRow o) =>
        string.Join(", ", new[] { o.IsLate ? "întârziată" : null, o.CreditHold ? "blocaj de credit" : null, o.AdvanceHold ? "așteaptă avansul" : null }
            .Where(s => s is not null));

    private static string? Money(decimal? value) => value?.ToString("#,##0.00", Ro);

    private static string Num(decimal value) => value.ToString("#,##0.###", Ro);

    private static string? Day(DateOnly? value) => value?.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
}

/// <summary>Un raport V7 ca sursa a trimiterii programate (A4.3): codul vizualizarii e codul raportului, filtrele vin din JSON-ul ei.</summary>
public sealed class SalesReportSource(ISender sender, string reportCode) : IReportSource
{
    public string ReportCode => reportCode;

    public Task<ReportTable> RunAsync(string? filtersJson, DateOnly today, CancellationToken ct) =>
        sender.Send(new GetSalesReportTable(reportCode, filtersJson, today), ct);
}
