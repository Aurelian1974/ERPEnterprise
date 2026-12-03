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
/// 6 actiune cu termen depasit, 7 propunere de termen, 8 furnizor din clasa C cu comenzi deschise.</summary>
public sealed record DashboardAlert(byte Kind, int PartnerId, string PartnerName, string? DocType, long? DocId, string? Number, DateOnly? Date, string? Detail);

public sealed record PurchasingDashboard(DashboardKpis Kpis, IReadOnlyList<DashboardAlert> Alerts, IReadOnlyList<SupplierRankingRow> Ranking);

/// <summary>Un raport din catalogul modulului (A7 10): grupa, partea care il defineste si ruta ecranului; Exportable = are export Excel din A7.</summary>
public sealed record PurchaseReportDto(string Code, string Group, string Name, string Part, string? Route, bool Exportable);

public sealed record ReportFile(string FileName, byte[] Content);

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
            result.Add((row, Math.Round(share, 2), Math.Round(before, 2), cls));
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

/// <summary>Exportul Excel al unui raport A7 din catalog (spend-suppliers, spend-items, dependency, performance, exceptions, evaluations).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReportView)]
public sealed record ExportPurchaseReport(string Code, DateOnly? From = null, DateOnly? To = null) : IQuery<ReportFile>;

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
        new("price-lists-expiring", "Configurare", "Liste de prețuri care expiră", "A1", "/achizitii/furnizori/preturi", false),
        new("requests-pending", "Necesar și oferte", "Referate în aprobare", "A2", "/achizitii/referate", false),
        new("rfqs", "Necesar și oferte", "Cereri de ofertă", "A2", "/achizitii/cereri-oferta", false),
        new("orders-open", "Comenzi", "Comenzi deschise", "A3", "/achizitii/comenzi", false),
        new("receipts", "Recepție", "Recepții pe perioadă", "A4", "/achizitii/receptii", false),
        new("invoices", "Facturi", "Facturi furnizori", "A5", "/achizitii/facturi", false),
        new("customs", "Import", "Registrul DVI", "A6", "/achizitii/dvi", false),
        new("import-shipments", "Import", "Importuri deschise", "A6", "/achizitii/importuri", false),
        new("performance", "Furnizori", "Performanța furnizorilor", "A7", "/achizitii/rapoarte/performanta", true),
        new("evaluations", "Furnizori", "Evaluări furnizori", "A7", "/achizitii/rapoarte/evaluari", true),
        new("spend-suppliers", "Analiză", "Cheltuiala pe furnizori (ABC)", "A7", "/achizitii/rapoarte/analiza", true),
        new("spend-items", "Analiză", "Cheltuiala pe articole", "A7", "/achizitii/rapoarte/analiza", true),
        new("price-history", "Analiză", "Istoricul prețurilor", "A7", "/achizitii/rapoarte/analiza", false),
        new("dependency", "Analiză", "Dependența de furnizor", "A7", "/achizitii/rapoarte/analiza", true),
        new("exceptions", "Control", "Jurnalul de excepții", "A7", "/achizitii/rapoarte/exceptii", true),
        new("trace", "Control", "Drumul documentului", "A7", "/achizitii/rapoarte/drum", false),
    ];
}

internal sealed class ExportPurchaseReportHandler(ISender sender, ISpreadsheetFiles files, ICurrentContext context, TimeProvider time)
    : IQueryHandler<ExportPurchaseReport, ReportFile>
{
    private static SpreadsheetColumn Col(string key, string header) => new(key, header, false, string.Empty);

    private static string N(decimal? v) => v?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;

    public async Task<ReportFile> Handle(ExportPurchaseReport request, CancellationToken cancellationToken)
    {
        var (from, to) = ReportPeriods.Resolve(request.From, request.To, OrderDays.Today(time));
        (string Sheet, SpreadsheetColumn[] Columns, List<IReadOnlyList<string?>> Rows) report;
        switch (request.Code)
        {
            case "spend-suppliers" or "spend-items":
                {
                    if (!context.HasPermission(PurchasingPermissions.ReportViewValue))
                    {
                        throw new ErpException(ErpErrorKind.Forbidden, CoreErrorCodes.Forbidden, "Raportul cere dreptul Purch.Report.ViewValue.");
                    }

                    var rows = await sender.Send(new GetSpendAnalysis(from, to, request.Code == "spend-items" ? (byte)2 : (byte)1), cancellationToken).ConfigureAwait(false);
                    report = ("Cheltuiala", [Col("label", "Denumire"), Col("spend", "Cheltuiala (lei)"), Col("share", "Pondere %"), Col("cumulative", "Cumulat %"),
                        Col("abc", "Clasa"), Col("score", "Scor"), Col("otif", "OTIF %"), Col("suppliers", "Furnizori")],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.Label, N(r.SpendRon), N(r.SharePct), N(r.CumulativePct), r.AbcClass, N(r.Score), N(r.OtifPct),
                            r.Suppliers.ToString(System.Globalization.CultureInfo.InvariantCulture)])]);
                    break;
                }

            case "dependency":
                {
                    var rows = await sender.Send(new GetSupplierDependency(from, to), cancellationToken).ConfigureAwait(false);
                    report = ("Dependenta", [Col("item", "Articol"), Col("supplier", "Furnizor"), Col("share", "Pondere %"), Col("spend", "Cheltuiala (lei)"),
                        Col("alternatives", "Alternative în catalog")],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.VariantLabel, r.PartnerName, N(r.SharePct), N(r.TotalSpendRon),
                            r.Alternatives.ToString(System.Globalization.CultureInfo.InvariantCulture)])]);
                    break;
                }

            case "performance":
                {
                    var rows = await sender.Send(new ListSupplierPerformance(from, to), cancellationToken).ConfigureAwait(false);
                    report = ("Performanta", [Col("supplier", "Furnizor"), Col("deliveries", "Livrări"), Col("otif", "OTIF %"), Col("quality", "Probleme calitate %"),
                        Col("invoices", "Facturi potrivite %"), Col("score", "Scor"), Col("class", "Clasa")],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.PartnerName, r.Score.Deliveries.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            N(r.Score.OtifPct), N(r.Score.QualityIssuePct), N(r.Score.InvoiceMatchPct), N(r.Score.Score), r.Score.Class.ToString()])]);
                    break;
                }

            case "exceptions":
                {
                    var rows = await sender.Send(new ListExceptionLog(from, to, Take: 1000), cancellationToken).ConfigureAwait(false);
                    report = ("Exceptii", [Col("date", "Data"), Col("code", "Excepția"), Col("doc", "Document"), Col("supplier", "Furnizor"), Col("amount", "Valoare (lei)"),
                        Col("requested", "Cerut de"), Col("approved", "Aprobat de"), Col("reason", "Motiv")],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.OccurredAt.ToString("dd.MM.yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture),
                            r.ExceptionCode, r.DocNumber, r.PartnerName, N(r.AmountRon), r.RequestedByName, r.ApprovedByName, r.Reason])]);
                    break;
                }

            case "evaluations":
                {
                    var rows = await sender.Send(new ListSupplierEvaluations(), cancellationToken).ConfigureAwait(false);
                    report = ("Evaluari", [Col("number", "Număr"), Col("supplier", "Furnizor"), Col("final", "Scor final"), Col("decision", "Decizie"),
                        Col("next", "Următoarea evaluare"), Col("actions", "Acțiuni deschise")],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.Number, r.PartnerName, N(r.FinalScore), r.Decision?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            r.NextEvaluationDate?.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture),
                            r.OpenActions.ToString(System.Globalization.CultureInfo.InvariantCulture)])]);
                    break;
                }

            default:
                throw new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["code"] = ["Raportul nu are export Excel."] });
        }

        var content = files.Write(report.Sheet, report.Columns, report.Rows, []);
        return new ReportFile($"{request.Code}-{from:yyyyMMdd}-{to:yyyyMMdd}.xlsx", content);
    }
}
