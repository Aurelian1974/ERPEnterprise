using MediatR;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Analysis;

// Analiza achizitiilor, tabloul de bord si catalogul rapoartelor (02.04 A7 3.1, 3.7, 3.8, 10; pasul A7.4). Analizele citesc vederea purch.vw_PurchaseFact, publicata
// si pentru Raportare; vizibilitatea pe achizitor (BuyerDataScope) se aplica in proceduri.

public sealed record SpendData(int Key, string? Label, decimal SpendRon, decimal QtyBase, int Suppliers);

public sealed record SpendRow(int Key, string Label, decimal SpendRon, decimal QtyBase, int Suppliers, decimal SharePct, decimal CumulativePct, string AbcClass, decimal? Score,
    decimal? OtifPct);

public sealed record PricePoint(DateOnly Date, byte FactType, int PartnerId, string PartnerName, string DocType, long DocId, decimal QtyBase, decimal UnitPriceRon,
    decimal? UnitCostRon);

public sealed record PriceReference(string Source, int PartnerId, string PartnerName, string CurrencyCode, decimal UnitPrice, decimal MinQty, DateOnly Since);

public sealed record PriceHistoryDto(int ItemVariantId, IReadOnlyList<PricePoint> Points, IReadOnlyList<PriceReference> References);

public sealed record DependencyRow(int ItemVariantId, string VariantLabel, int PartnerId, string PartnerName, decimal SupplierSpendRon, decimal TotalSpendRon, decimal SharePct,
    int Alternatives);

public sealed record DashboardKpis(decimal OrderedThisMonthRon, decimal? Otif3MonthsPct, int LateDeliveries, int BlockedInvoices, decimal UnbilledReceiptsRon, int OpenImports,
    decimal AwardSavingsYtdRon);

/// <summary>O alerta a tabloului de bord (A7 3.8): Kind 1 comanda neconfirmata, 2 livrare intarziata, 3 lista care expira, 4 certificat care expira, 5 evaluare scadenta,
/// 6 actiune cu termen depasit, 7 propunere de termen, 8 furnizor din clasa C cu comenzi deschise, 9 furnizor blocat (Detail = motivul).</summary>
public sealed record DashboardAlert(byte Kind, int PartnerId, string PartnerName, string? DocType, long? DocId, string? Number, DateOnly? Date, string? Detail);

public sealed record PurchasingDashboard(DashboardKpis Kpis, IReadOnlyList<DashboardAlert> Alerts, IReadOnlyList<SupplierRankingRow> Ranking);

/// <summary>Un raport din catalogul modulului (A7 10): grupa, partea care il defineste si ruta ecranului; Exportable = are export Excel din A7.</summary>
public sealed record PurchaseReportDto(string Code, string Group, string Name, string Part, string? Route, bool Exportable);

public interface IPurchaseAnalysisStore
{
    Task<IReadOnlyList<SpendData>> GetSpendAsync(int companyId, DateOnly from, DateOnly to, byte groupBy, int? buyerId, CancellationToken ct);

    Task<PriceHistoryDto> GetPriceHistoryAsync(int companyId, int itemVariantId, DateOnly from, DateOnly to, CancellationToken ct);

    Task<IReadOnlyList<DependencyRow>> GetDependencyAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct);

    Task<(DashboardKpis Kpis, IReadOnlyList<DashboardAlert> Alerts)> GetDashboardAsync(int companyId, DateOnly today, int? buyerId, CancellationToken ct);
}

/// <summary>Clasele ABC (A7 3.7): A pana la 80% din cheltuiala cumulata, B pana la 95%, C restul; un rand intra in clasa in care incepe.</summary>
public static class AbcRules
{
    public static IReadOnlyList<(SpendData Row, decimal SharePct, decimal CumulativePct, string Class)> Classify(IReadOnlyList<SpendData> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var total = rows.Where(r => r.SpendRon > 0m).Sum(r => r.SpendRon);
        var result = new List<(SpendData, decimal, decimal, string)>();
        decimal before = 0m;
        foreach (var row in rows.OrderByDescending(r => r.SpendRon))
        {
            var share = total <= 0m ? 0m : row.SpendRon / total * 100m;
            var cls = before < 80m ? "A" : before < 95m ? "B" : "C";
            before += share;
            result.Add((row, Indicator.Round(share, 2), Indicator.Round(before, 2), cls));
        }

        return result;
    }
}

internal static class ReportPeriods
{
    public static (DateOnly From, DateOnly To) Resolve(DateOnly? from, DateOnly? to, DateOnly today) =>
        (from ?? new DateOnly(today.Year, today.Month, 1).AddMonths(-11), to ?? today);
}

/// <summary>Cheltuiala pe furnizori (GroupBy 1, cu scorul si OTIF-ul) sau pe articole (2, cu numarul de furnizori), cu clasa ABC (A7 3.7).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReportViewValue)]
public sealed record GetSpendAnalysis(DateOnly? From = null, DateOnly? To = null, byte GroupBy = 1) : IQuery<IReadOnlyList<SpendRow>>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReportViewValue)]
public sealed record GetPriceHistory(int ItemVariantId, DateOnly? From = null, DateOnly? To = null) : IQuery<PriceHistoryDto>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReportViewValue)]
public sealed record GetSupplierDependency(DateOnly? From = null, DateOnly? To = null) : IQuery<IReadOnlyList<DependencyRow>>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.DashboardView)]
public sealed record GetPurchasingDashboard : IQuery<PurchasingDashboard>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReportView)]
public sealed record ListPurchaseReports : IQuery<IReadOnlyList<PurchaseReportDto>>;

/// <summary>Tabelul unui raport A7 din catalog, pentru exportul si trimiterea programata (motorul comun, A4); drepturile raportului se verifica la construire.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReportView)]
public sealed record GetPurchaseReportTable(string Code, DateOnly? From = null, DateOnly? To = null) : IQuery<ReportTable>;

/// <summary>Exportul unui raport din catalog (rapoartele A1–A6 prin listele documentelor; spend-suppliers, spend-items, dependency, spend-comparison, payment-terms,
/// performance, exceptions, exceptions-by-approver, exceptions-repeated, evaluations) in Excel, CSV sau PDF (motorul comun, A4.2).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReportView)]
public sealed record ExportPurchaseReport(string Code, DateOnly? From = null, DateOnly? To = null, ReportFormat Format = ReportFormat.Excel) : IQuery<ExportedFile>;

internal sealed class GetSpendAnalysisHandler(IPurchaseAnalysisStore store, ISupplierPerformanceReader performance, BuyerVisibility visibility, ICurrentContext context,
    TimeProvider time) : IQueryHandler<GetSpendAnalysis, IReadOnlyList<SpendRow>>
{
    public async Task<IReadOnlyList<SpendRow>> Handle(GetSpendAnalysis request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var (from, to) = ReportPeriods.Resolve(request.From, request.To, OrderDays.Today(time));
        var buyer = await visibility.RestrictToAsync(cancellationToken).ConfigureAwait(false);
        var rows = await store.GetSpendAsync(companyId, from, to, request.GroupBy == 2 ? (byte)2 : (byte)1, buyer, cancellationToken).ConfigureAwait(false);
        var scores = request.GroupBy == 2 || rows.Count == 0 ? new Dictionary<int, SupplierScoreDto>()
            : (await performance.GetScoresAsync(companyId, [.. rows.Select(r => r.Key)], cancellationToken).ConfigureAwait(false)).ToDictionary(s => s.PartnerId);
        return [.. AbcRules.Classify(rows).Select(x => new SpendRow(x.Row.Key, x.Row.Label ?? string.Empty, x.Row.SpendRon, x.Row.QtyBase, x.Row.Suppliers, x.SharePct,
            x.CumulativePct, x.Class, scores.GetValueOrDefault(x.Row.Key)?.Score, scores.GetValueOrDefault(x.Row.Key)?.OtifPct))];
    }
}

internal sealed class GetPriceHistoryHandler(IPurchaseAnalysisStore store, ICurrentContext context, TimeProvider time) : IQueryHandler<GetPriceHistory, PriceHistoryDto>
{
    public Task<PriceHistoryDto> Handle(GetPriceHistory request, CancellationToken cancellationToken)
    {
        var (from, to) = ReportPeriods.Resolve(request.From, request.To, OrderDays.Today(time));
        return store.GetPriceHistoryAsync(context.CompanyId, request.ItemVariantId, from, to, cancellationToken);
    }
}

internal sealed class GetSupplierDependencyHandler(IPurchaseAnalysisStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetSupplierDependency, IReadOnlyList<DependencyRow>>
{
    public Task<IReadOnlyList<DependencyRow>> Handle(GetSupplierDependency request, CancellationToken cancellationToken)
    {
        var (from, to) = ReportPeriods.Resolve(request.From, request.To, OrderDays.Today(time));
        return store.GetDependencyAsync(context.CompanyId, from, to, cancellationToken);
    }
}

internal sealed class GetPurchasingDashboardHandler(IPurchaseAnalysisStore store, ISender sender, BuyerVisibility visibility, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetPurchasingDashboard, PurchasingDashboard>
{
    public async Task<PurchasingDashboard> Handle(GetPurchasingDashboard request, CancellationToken cancellationToken)
    {
        var buyer = await visibility.RestrictToAsync(cancellationToken).ConfigureAwait(false);
        var (kpis, alerts) = await store.GetDashboardAsync(context.CompanyId, OrderDays.Today(time), buyer, cancellationToken).ConfigureAwait(false);
        var ranking = await sender.Send(new ListSupplierPerformance(), cancellationToken).ConfigureAwait(false);
        return new PurchasingDashboard(kpis, alerts, [.. ranking.Take(10)]);
    }
}

internal sealed class ListPurchaseReportsHandler : IQueryHandler<ListPurchaseReports, IReadOnlyList<PurchaseReportDto>>
{
    public Task<IReadOnlyList<PurchaseReportDto>> Handle(ListPurchaseReports request, CancellationToken cancellationToken) =>
        Task.FromResult(PurchaseReportCatalog.All);
}

/// <summary>Catalogul rapoartelor de achizitii (A7 10): rapoartele A1–A6 cu ecranul lor si rapoartele noi din A7.</summary>
public static class PurchaseReportCatalog
{
    public static IReadOnlyList<PurchaseReportDto> All { get; } =
    [
        new("price-lists-expiring", "Configurare", "Liste de prețuri care expiră", "A1", "/achizitii/furnizori/preturi", true),
        new("requests-pending", "Necesar și oferte", "Referate în aprobare", "A2", "/achizitii/referate", true),
        new("rfqs", "Necesar și oferte", "Cereri de ofertă", "A2", "/achizitii/cereri-oferta", true),
        new("orders-open", "Comenzi", "Comenzi deschise", "A3", "/achizitii/comenzi", true),
        new("receipts", "Recepție", "Recepții pe perioadă", "A4", "/achizitii/receptii", true),
        new("invoices", "Facturi", "Facturi furnizori", "A5", "/achizitii/facturi", true),
        new("customs", "Import", "Registrul DVI", "A6", "/achizitii/dvi", true),
        new("import-shipments", "Import", "Importuri deschise", "A6", "/achizitii/importuri", true),
        new("performance", "Furnizori", "Performanța furnizorilor", "A7", "/achizitii/rapoarte/performanta", true),
        new("evaluations", "Furnizori", "Evaluări furnizori", "A7", "/achizitii/rapoarte/evaluari", true),
        new("spend-suppliers", "Analiză", "Cheltuiala pe furnizori (ABC)", "A7", "/achizitii/rapoarte/analiza", true),
        new("spend-items", "Analiză", "Cheltuiala pe articole", "A7", "/achizitii/rapoarte/analiza", true),
        new("price-history", "Analiză", "Istoricul prețurilor", "A7", "/achizitii/rapoarte/analiza", false),
        new("dependency", "Analiză", "Dependența de furnizor", "A7", "/achizitii/rapoarte/analiza", true),
        new("spend-comparison", "Analiză", "Comparație cu anul trecut", "A7", "/achizitii/rapoarte/analiza", true),
        new("payment-terms", "Analiză", "Termenul mediu de plată", "A7", "/achizitii/rapoarte/analiza", true),
        new("exceptions", "Control", "Jurnalul de excepții", "A7", "/achizitii/rapoarte/exceptii", true),
        new("exceptions-by-approver", "Control", "Excepții pe aprobator", "A7", "/achizitii/rapoarte/exceptii", true),
        new("exceptions-repeated", "Control", "Excepții repetate", "A7", "/achizitii/rapoarte/exceptii", true),
        new("trace", "Control", "Drumul documentului", "A7", "/achizitii/rapoarte/drum", false),
    ];
}

internal sealed class GetPurchaseReportTableHandler(ISender sender, ICurrentContext context, TimeProvider time) : IQueryHandler<GetPurchaseReportTable, ReportTable>
{
    private static ReportColumn Col(string key, string header) => new(key, header);

    private static ReportColumn Num(string key, string header) => new(key, header, true);

    private static string N(decimal? v) => v?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>Decizia evaluarii cu textele ecranului (a7-06), nu cu cifra ei.</summary>
    private static string DecisionText(byte? decision) => decision switch
    {
        null => string.Empty,
        (byte)EvaluationDecision.Approved => "Aprobat",
        (byte)EvaluationDecision.ConditionallyApproved => "Aprobat condiționat",
        (byte)EvaluationDecision.NotApproved => "Neaprobat",
        _ => decision.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    public async Task<ReportTable> Handle(GetPurchaseReportTable request, CancellationToken cancellationToken)
    {
        var today = OrderDays.Today(time);
        var (from, to) = ReportPeriods.Resolve(request.From, request.To, today);
        (string Title, string Sheet, ReportColumn[] Columns, List<IReadOnlyList<string?>> Rows) report;
        string? periodNote = null;
        switch (request.Code)
        {
            case "spend-suppliers" or "spend-items":
                {
                    if (!context.HasPermission(PurchasingPermissions.ReportViewValue))
                    {
                        throw new ErpException(ErpErrorKind.Forbidden, CoreErrorCodes.Forbidden, "Raportul cere dreptul Purch.Report.ViewValue.");
                    }

                    var rows = await sender.Send(new GetSpendAnalysis(from, to, request.Code == "spend-items" ? (byte)2 : (byte)1), cancellationToken).ConfigureAwait(false);
                    report = (request.Code == "spend-items" ? "Cheltuiala pe articole" : "Cheltuiala pe furnizori", "Cheltuiala", [Col("label", "Denumire"), Num("spend", "Cheltuiala (lei)"), Num("share", "Pondere %"), Num("cumulative", "Cumulat %"),
                        Col("abc", "Clasa"), Num("score", "Scor"), Num("otif", "OTIF %"), Num("suppliers", "Furnizori")],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.Label, N(r.SpendRon), N(r.SharePct), N(r.CumulativePct), r.AbcClass, N(r.Score), N(r.OtifPct),
                            r.Suppliers.ToString(System.Globalization.CultureInfo.InvariantCulture)])]);
                    break;
                }

            case "dependency":
                {
                    var rows = await sender.Send(new GetSupplierDependency(from, to), cancellationToken).ConfigureAwait(false);
                    report = ("Dependența de furnizor", "Dependenta", [Col("item", "Articol"), Col("supplier", "Furnizor"), Num("share", "Pondere %"), Num("spend", "Cheltuiala (lei)"),
                        Num("alternatives", "Alternative în catalog")],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.VariantLabel, r.PartnerName, N(r.SharePct), N(r.TotalSpendRon),
                            r.Alternatives.ToString(System.Globalization.CultureInfo.InvariantCulture)])]);
                    break;
                }

            case "performance":
                {
                    var rows = await sender.Send(new ListSupplierPerformance(from, to), cancellationToken).ConfigureAwait(false);
                    report = ("Performanța furnizorilor", "Performanta", [Col("supplier", "Furnizor"), Num("deliveries", "Livrări"), Num("otif", "OTIF %"), Num("quality", "Probleme calitate %"),
                        Num("invoices", "Facturi potrivite %"), Num("score", "Scor"), Col("class", "Clasa")],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.PartnerName, r.Score.Deliveries.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            N(r.Score.OtifPct), N(r.Score.QualityIssuePct), N(r.Score.InvoiceMatchPct), N(r.Score.Score), r.Score.Class.ToString()])]);
                    break;
                }

            case "exceptions":
                {
                    var rows = await sender.Send(new ListAllExceptions(from, to), cancellationToken).ConfigureAwait(false);
                    report = ("Jurnalul de excepții", "Exceptii", [Col("date", "Data"), Col("code", "Excepția"), Col("doc", "Document"), Col("supplier", "Furnizor"), Num("amount", "Valoare (lei)"),
                        Col("requested", "Cerut de"), Col("approved", "Aprobat de"), Col("reason", "Motiv")],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.OccurredAt.ToString("dd.MM.yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture),
                            r.ExceptionCode, r.DocNumber, r.PartnerName, N(r.AmountRon), r.RequestedByName, r.ApprovedByName, r.Reason])]);
                    break;
                }

            case "spend-comparison":
                {
                    var data = await sender.Send(new GetSpendComparison(from, to), cancellationToken).ConfigureAwait(false);
                    report = ("Comparație cu anul trecut", "Comparatie", [Col("label", "Furnizor"), Num("current", "Perioada (lei)"), Num("previous", "Anul trecut (lei)"),
                        Num("delta", "Diferența (lei)"), Num("deltaPct", "Diferența %")],
                        [.. data.Rows.Select(r => (IReadOnlyList<string?>)[r.Label, N(r.CurrentRon), N(r.PreviousRon), N(r.DeltaRon), N(r.DeltaPct)])]);
                    break;
                }

            case "payment-terms":
                {
                    var rows = await sender.Send(new GetPaymentTermAnalysis(from, to), cancellationToken).ConfigureAwait(false);
                    report = ("Termenul mediu de plată", "Termen plata", [Col("supplier", "Furnizor"), Num("terms", "Termen din condiții (zile)"), Num("invoices", "Facturi"),
                        Num("invoiced", "Facturat (lei)"), Num("contractual", "Termen contractual (zile)"), Num("paid", "Facturi achitate"), Num("actual", "Termen real (zile)")],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.PartnerName, r.TermsDays?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            r.Invoices.ToString(System.Globalization.CultureInfo.InvariantCulture), N(r.InvoicedRon), N(r.ContractualDays),
                            r.PaidInvoices.ToString(System.Globalization.CultureInfo.InvariantCulture), N(r.ActualDays)])]);
                    break;
                }

            case "exceptions-by-approver":
                {
                    var rows = await sender.Send(new GetExceptionsByApprover(from, to), cancellationToken).ConfigureAwait(false);
                    report = ("Excepții pe aprobator", "Pe aprobator", [Col("approver", "Aprobator"), Col("code", "Excepția"), Num("count", "Excepții"), Num("amount", "Valoare (lei)"),
                        Num("self", "Cerute de el însuși"), Num("suppliers", "Furnizori")],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.ApprovedByName, r.ExceptionCode, r.Exceptions.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            N(r.AmountRon), r.SelfApproved.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            r.Suppliers.ToString(System.Globalization.CultureInfo.InvariantCulture)])]);
                    break;
                }

            case "exceptions-repeated":
                {
                    var rows = await sender.Send(new GetRepeatedExceptions(from, to), cancellationToken).ConfigureAwait(false);
                    report = ("Excepții repetate", "Repetate", [Col("supplier", "Furnizor"), Col("item", "Articol"), Col("code", "Excepția"), Num("count", "Apariții"),
                        Num("months", "Luni"), Num("amount", "Valoare (lei)"), Col("last", "Ultima")],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.PartnerName, r.VariantLabel, r.ExceptionCode, r.Occurrences.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            r.Months.ToString(System.Globalization.CultureInfo.InvariantCulture), N(r.AmountRon),
                            r.LastAt.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture)])]);
                    break;
                }

            case "evaluations":
                {
                    var rows = await sender.Send(new ListSupplierEvaluations(All: true), cancellationToken).ConfigureAwait(false);
                    periodNote = "Toate evaluările";
                    report = ("Evaluările furnizorilor", "Evaluari", [Col("number", "Număr"), Col("supplier", "Furnizor"), Num("final", "Scor final"), Col("decision", "Decizie"),
                        Col("next", "Următoarea evaluare"), Num("actions", "Acțiuni deschise")],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.Number, r.PartnerName, N(r.FinalScore), DecisionText(r.Decision),
                            r.NextEvaluationDate?.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture),
                            r.OpenActions.ToString(System.Globalization.CultureInfo.InvariantCulture)])]);
                    break;
                }

            default:
                {
                    var document = await DocumentReportTables.BuildAsync(sender, request.Code, from, to, request.From is not null || request.To is not null, today,
                        cancellationToken).ConfigureAwait(false)
                        ?? throw new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["code"] = ["Raportul nu are export Excel."] });
                    report = (document.Title, document.Sheet, document.Columns, document.Rows);
                    periodNote = document.PeriodNote;
                    break;
                }
        }

        return new ReportTable(report.Title, report.Sheet, report.Columns, report.Rows,
            [periodNote ?? $"Perioada: {from.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture)} – {to.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture)}"]);
    }
}

internal sealed class ExportPurchaseReportHandler(ISender sender, IReportExporter exporter, TimeProvider time) : IQueryHandler<ExportPurchaseReport, ExportedFile>
{
    public async Task<ExportedFile> Handle(ExportPurchaseReport request, CancellationToken cancellationToken)
    {
        var (from, to) = ReportPeriods.Resolve(request.From, request.To, OrderDays.Today(time));
        // Perioada ceruta trece neschimbata: rapoartele de stare curenta (A1–A6 „deschise”, „care expira”) filtreaza doar pe o perioada data explicit.
        var table = await sender.Send(new GetPurchaseReportTable(request.Code, request.From, request.To), cancellationToken).ConfigureAwait(false);
        return await exporter.ExportAsync(table, request.Format, $"{request.Code}-{from:yyyyMMdd}-{to:yyyyMMdd}", OrderDays.Today(time), cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Rapoartele A7 ca surse ale trimiterii programate (A4.3): codul vizualizarii (purch.Spend …) e dus la raportul din catalog; filtrul de grupare al analizei
/// (groupBy 1 furnizori, 2 articole) vine din JSON-ul vizualizarii. Rularea trece prin MediatR, deci in contextul destinatarului.
/// </summary>
public sealed class PurchaseReportSource(ISender sender, string reportCode, Func<string?, string> catalogCode) : IReportSource
{
    public string ReportCode => reportCode;

    public Task<ReportTable> RunAsync(string? filtersJson, DateOnly today, CancellationToken ct) =>
        sender.Send(new GetPurchaseReportTable(catalogCode(filtersJson), null, today), ct);

    /// <summary>Gruparea salvata a analizei de cheltuieli; fara ea sau cu o valoare necunoscuta, pe furnizori.</summary>
    public static string SpendCode(string? filtersJson)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(filtersJson ?? "{}");
            return doc.RootElement.TryGetProperty("groupBy", out var g) && g.ValueKind == System.Text.Json.JsonValueKind.Number && g.GetInt32() == 2 ? "spend-items" : "spend-suppliers";
        }
        catch (System.Text.Json.JsonException)
        {
            return "spend-suppliers";
        }
    }
}

