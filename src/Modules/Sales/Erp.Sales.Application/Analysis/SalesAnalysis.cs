using System.Globalization;
using System.Text;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;
using Erp.Sales.Application.Credit;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.Analysis;

// Vanzari V7.1 (02.03, V7 3.2–3.8, 4): rapoartele din faptul de vanzare (vanzari si marja, realizat fata de tinta, nivel de servire, tablou de bord), tintele,
// reatribuirea, marja definitiva, jurnalul de exceptii, drumul documentului si setarile V7.

/// <summary>Filtrul de vizibilitate al rapoartelor: fara agent = toate datele; cu agent = vanzarile lui, iar cu Team si ale echipei lui.</summary>
public sealed record AnalysisScope(int? AgentId, bool Team);

/// <summary>Un rand al raportului „Vanzari si marja”. Costul si marja lipsesc (null) fara dreptul Sales.Report.ViewMargin.</summary>
public sealed record SalesMarginRow(int? KeyId, string? Name, decimal QtyBase, decimal NetAmountRon, decimal? CostAmountRon, decimal? MarginRon, decimal? MarginPct,
    decimal? ProvisionalCostRon, decimal CollectedAmountRon, int RowsCount, int FinalRows, int Customers);

/// <summary>Corectiile de cost ale perioadei, pe felul ajustarii din Stocuri: explicatia diferentei fata de marja provizorie.</summary>
public sealed record MarginCostChange(byte AdjustmentKind, decimal AmountRon, int Changes);

public sealed record SalesMarginReport(DateOnly From, DateOnly To, byte GroupBy, bool ShowsMargin, IReadOnlyList<SalesMarginRow> Rows, SalesMarginRow Total,
    IReadOnlyList<MarginCostChange> CostChanges);

public sealed record SalesMarginData(int? KeyId, string? Name, decimal QtyBase, decimal NetAmountRon, decimal CostAmountRon, decimal ProvisionalCostRon,
    decimal CollectedAmountRon, int RowsCount, int FinalRows, int Customers);

/// <summary>Dimension: 1 agent · 2 zona · 3 echipa (seful) · 4 grupa de articole · 5 canal · 6 client. Measure: 1 vanzare neta · 2 marja · 3 cantitate · 4 clienti activi.</summary>
public sealed record SalesTargetRow(int Id, byte Dimension, int DimensionId, string? Name, byte Measure, decimal TargetValue, decimal Realized, decimal? AchievementPct,
    DateOnly? ReachedOn);

public sealed record SalesTargetInput(byte Dimension, int DimensionId, byte Measure, decimal? TargetValue);

public sealed record LostSaleRow(int? ReasonId, string? ReasonCode, string? ReasonName, int ItemVariantId, string VariantCode, string VariantName, int Lines, decimal LostQty,
    decimal LostAmountRon);

public sealed record ServiceLevelData(int Lines, int Otif, int OnTime, int Complete, int PromisedAsRequested, decimal ConfirmedQty, decimal DeliveredQty, decimal LostAmountRon);

/// <summary>Nivelul de servire al perioadei (V7 3.5): procentele sunt null cand nu exista linii promise in perioada.</summary>
public sealed record ServiceLevelReport(DateOnly From, DateOnly To, int Lines, int Otif, int OnTime, int Complete, int PromisedAsRequested, decimal? OtifPct,
    decimal? OnTimePct, decimal? CompletePct, decimal? FillRatePct, decimal LostAmountRon, IReadOnlyList<LostSaleRow> Lost, IReadOnlyList<ServiceCustomerRow> Customers);

public sealed record ServiceCustomerData(int PartnerId, string PartnerName, int Lines, int Otif, decimal ConfirmedQty, decimal DeliveredQty);

/// <summary>Nivelul de servire al unui client (macheta v7-05): liniile promise, OTIF si umplerea (cantitatea livrata din cea confirmata).</summary>
public sealed record ServiceCustomerRow(int PartnerId, string PartnerName, int Lines, decimal? OtifPct, decimal? FillRatePct);

public sealed record DashboardMonth(DateOnly PeriodMonth, decimal NetAmountRon, decimal? MarginRon);

/// <summary>Clientul din topul lunii: ChangePct fata de aceeasi luna a anului trecut (null fara vanzare atunci); Class = clasa ABC pe ultimele 12 luni.</summary>
public sealed record DashboardCustomer(int PartnerId, string PartnerName, decimal NetAmountRon, decimal? MarginRon, decimal PrevYearNetRon, decimal? ChangePct, string Class);

/// <summary>Agentul in luna curenta: vanzarea neta, tinta de vanzare neta (daca are) si realizarea.</summary>
public sealed record DashboardAgent(int AgentId, string AgentName, decimal NetAmountRon, decimal? TargetValue, decimal? AchievementPct);

public sealed record DashboardData(decimal MonthNetRon, decimal MonthCostRon, decimal PrevNetRon, decimal PrevCostRon, int MonthCustomers, int OpenOrders,
    decimal OpenOrdersRon, int OverdueInvoices, decimal? AgentTargetValue, decimal? TargetValue);

public sealed record DashboardMonthData(DateOnly PeriodMonth, decimal NetAmountRon, decimal CostAmountRon);

public sealed record DashboardCustomerData(int PartnerId, string PartnerName, decimal NetAmountRon, decimal CostAmountRon, decimal PrevYearNetRon);

public sealed record DashboardAgentData(int AgentId, string AgentName, decimal NetAmountRon, decimal? TargetValue);

public sealed record DashboardSource(DashboardData Data, IReadOnlyList<DashboardMonthData> Months, IReadOnlyList<DashboardCustomerData> Top,
    IReadOnlyList<DashboardAgentData> Agents, IReadOnlyList<CustomerSalesData> YearCustomers);

public sealed record SalesDashboard(DateOnly Today, bool ShowsMargin, decimal MonthNetRon, decimal? MonthMarginRon, decimal? MonthMarginPct, decimal PrevNetRon,
    decimal? PrevMarginRon, int MonthCustomers, int OpenOrders, decimal OpenOrdersRon, int OverdueInvoices, decimal? TargetValue, decimal? AchievementPct,
    IReadOnlyList<DashboardMonth> Months, IReadOnlyList<DashboardCustomer> TopCustomers, IReadOnlyList<DashboardAgent> Agents)
{
    /// <summary>Variatia vanzarilor lunii fata de luna trecuta, in procente cu o zecimala; null cand luna trecuta e zero.</summary>
    public decimal? MonthChangePct => AnalysisMath.ChangePct(MonthNetRon, PrevNetRon);
}

public sealed record SalesExceptionRow(long Id, DateTime OccurredAt, string ExceptionCode, string DocType, long DocId, long? DocLineId, string? DocNumber, int? PartnerId,
    string? PartnerName, int? AgentId, string? AgentName, decimal? AmountRon, string? Details, int RequestedBy, string RequestedByName, int ApprovedBy,
    string ApprovedByName, string Reason);

public sealed record SalesTraceNodeData(string DocType, long DocId, string? Number, DateOnly? DocDate, byte? Status, string? PartnerName, decimal? ValueRon,
    string? ValidatedByName, string? Pending);

/// <summary>Un document atasat altuia fara legatura in Nucleu: nota de credit a unei facturi sau a unui retur.</summary>
public sealed record SalesTraceAttached(string ParentType, long ParentId, string DocType, long DocId);

public sealed record SalesTraceLinkDto(string ConsumptionGroup, decimal? Qty, decimal? Amount, byte State);

/// <summary>
/// Un nod al drumului (V7 3.6): Depth negativ = sursa (amonte), pozitiv = generat din el (aval), 0 = documentul cerut. CollectedRon doar pentru facturi (F3);
/// Pending: ce asteapta ramura (NOT_DELIVERED, NOT_INVOICED, RETURN_UNDECIDED, CREDIT_APPROVAL, OVERDUE).
/// </summary>
public sealed record SalesTraceNodeDto(string DocumentType, long DocumentId, int Depth, string? ParentType, long? ParentId, string? Number, DateOnly? DocDate, byte? Status,
    string? PartnerName, decimal? ValueRon, string? ValidatedByName, string? Pending, IReadOnlyList<SalesTraceLinkDto> Links, decimal? CollectedRon, bool IsCancelled);

public sealed record SalesDocumentTraceDto(string DocumentType, long DocumentId, IReadOnlyList<SalesTraceNodeDto> Nodes);

public sealed record SalesOrderLineQuantities(long OrderLineId, string? VariantCode, string? VariantName, decimal QuotedQty, decimal OrderedQty, decimal DeliveredQty,
    decimal ReturnedQty, decimal InvoicedQty, decimal CreditedQty, decimal ClosedQty, decimal InvoicedRon);

public sealed record SalesOrderLineInvoice(long InvoiceId, decimal LineValueRon, decimal InvoiceValueRon, decimal InvoiceTotalRon);

/// <summary>Drumul liniei de comanda (V7 3.6, 4.4), in UM de baza; CollectedRon e partea incasata din valoarea facturata a liniei.</summary>
public sealed record SalesOrderLineTraceDto(long OrderLineId, string? VariantCode, string? VariantName, decimal QuotedQty, decimal OrderedQty, decimal DeliveredQty,
    decimal ReturnedQty, decimal InvoicedQty, decimal CreditedQty, decimal ClosedQty, decimal InvoicedRon, decimal CollectedRon);

public sealed record ReportSettingsDto(decimal ServiceCompleteTolerancePct, byte ServiceOnTimeLateDays, byte CommissionCalcDay, short InactiveCustomerDays,
    decimal DecliningCustomerPct, decimal ClassAPct, decimal ClassBPct, byte[] RowVersion);

public sealed record CostAdjustmentShare(long MovementId, decimal Amount);

/// <summary>Suma incasata a unei facturi: cea alocata in Finante, in moneda facturii (V5 3.1).</summary>
public sealed record InvoiceCollected(long InvoiceId, decimal Amount);

/// <summary>Accesul la date al analizelor (sales.usp_Report_*, usp_SalesTarget_*, usp_Fact_*, usp_ExceptionLog_*, usp_Document_Trace, usp_ReportSettings_*).</summary>
public interface ISalesAnalysisStore
{
    Task<(IReadOnlyList<SalesMarginData> Rows, IReadOnlyList<MarginCostChange> Changes)> GetMarginAsync(int companyId, DateOnly from, DateOnly to, byte groupBy,
        AnalysisScope scope, CancellationToken ct);

    Task<IReadOnlyList<SalesTargetRow>> GetTargetsAsync(int companyId, int year, int month, AnalysisScope scope, CancellationToken ct);

    /// <summary>Scrie tintele lunii (valoarea goala sterge tinta); dublura in lista: 52810; valori nevalide: 52811.</summary>
    Task SaveTargetsAsync(int companyId, int year, int month, IReadOnlyList<SalesTargetInput> targets, int userId, CancellationToken ct);

    Task<int> GenerateTargetsAsync(int companyId, int year, int month, byte dimension, decimal growthPct, int userId, CancellationToken ct);

    /// <summary>Identificatorii codurilor din fisierul de tinte, pe rand (sales.usp_SalesTarget_ResolveCodes); gol = codul nu exista.</summary>
    Task<IReadOnlyDictionary<int, int?>> ResolveTargetCodesAsync(int companyId, IReadOnlyList<(int Row, byte Dimension, string Code)> codes, CancellationToken ct);

    Task<bool> MarkTargetReachedAsync(int companyId, int id, DateOnly today, CancellationToken ct);

    Task RefreshServiceAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct);

    Task<(ServiceLevelData Summary, IReadOnlyList<LostSaleRow> Lost, IReadOnlyList<ServiceCustomerData> Customers)> GetServiceLevelAsync(int companyId, DateOnly from, DateOnly to, AnalysisScope scope,
        CancellationToken ct);

    Task<DashboardSource> GetDashboardAsync(int companyId, DateOnly today, AnalysisScope scope, CancellationToken ct);

    Task<int> FinalizeAsync(int companyId, int year, int month, CancellationToken ct);

    /// <summary>Muta randurile de la un agent la altul, cu motiv si cu inregistrare in jurnalul de exceptii; fara motiv: 52802.</summary>
    Task<int> ReassignAsync(int companyId, int fromAgentId, int toAgentId, DateOnly from, DateOnly to, int? partnerId, string reason, int userId, CancellationToken ct);

    Task<int> ApplyCostAdjustmentAsync(int companyId, Guid eventId, byte adjustmentKind, DateOnly accountingDate, IReadOnlyList<CostAdjustmentShare> lines,
        CancellationToken ct);

    Task ApplyCollectionAsync(int companyId, long allocationId, long invoiceId, decimal amountRon, DateOnly collectedOn, bool isUndo, CancellationToken ct);

    /// <summary>Tine factura blocata pana la sfarsitul tranzactiei, ca suma incasata sa se citeasca si sa se scrie fara alt mesaj la mijloc.</summary>
    Task LockInvoiceAsync(int companyId, long invoiceId, CancellationToken ct);

    /// <summary>
    /// Scrie suma incasata si starea Validata / Incasata care vine din ea; onlyMissing: numai facturile inca neverificate. Intoarce cate au trecut in Incasata.
    /// </summary>
    Task<int> SetCollectedAsync(int companyId, IReadOnlyList<InvoiceCollected> invoices, bool onlyMissing, CancellationToken ct);

    /// <summary>Facturile dinaintea sumei incasate, inca neverificate (R261), cel mult take.</summary>
    Task<IReadOnlyList<long>> ListUncheckedInvoicesAsync(int companyId, int take, CancellationToken ct);

    Task WriteExceptionAsync(SalesExceptionDto exception, CancellationToken ct);

    Task<IReadOnlyList<SalesExceptionRow>> ListExceptionsAsync(int companyId, DateOnly from, DateOnly to, string? code, int? approvedBy, int? partnerId, int skip,
        int take, CancellationToken ct);

    Task<(IReadOnlyList<SalesTraceNodeData> Nodes, IReadOnlyList<SalesTraceAttached> Attached)> GetTraceNodesAsync(int companyId, IReadOnlyCollection<(string DocType, long DocId)> docs, DateOnly today, CancellationToken ct);

    /// <summary>Facturile corectate de nota de credit si returul din care vine; gol la orice alt document.</summary>
    Task<IReadOnlyList<SalesTraceAttached>> ListCreditSourcesAsync(int companyId, long creditNoteId, CancellationToken ct);

    Task<(SalesOrderLineQuantities Quantities, IReadOnlyList<SalesOrderLineInvoice> Invoices)> GetOrderLineAsync(int companyId, long orderLineId, CancellationToken ct);

    Task<ReportSettingsDto> GetSettingsAsync(int companyId, CancellationToken ct);

    Task<SalesSaved> SaveSettingsAsync(int companyId, SaveReportSettings settings, int userId, CancellationToken ct);

    Task<CustomerSalesSummaryDto> GetCustomerSummaryAsync(int companyId, int partnerId, DateOnly from, DateOnly to, CancellationToken ct);
}

/// <summary>
/// Vizibilitatea datelor in rapoarte (V1 SalesDataScope; V7 regula 6): toate datele, echipa (agentul si cei condusi de el) sau doar vanzarile agentului
/// legat de utilizator. Un utilizator fara agent, cu vizibilitate restransa, nu vede nimic.
/// </summary>
public sealed class SalesAnalysisAccess(ISalesCreditStore credit, ICurrentContext context, TimeProvider time)
{
    public bool ShowsMargin => context.HasPermission(SalesPermissions.ReportViewMargin);

    public async Task<AnalysisScope> ScopeAsync(CancellationToken ct)
    {
        var v = await credit.GetVisibilityAsync(context.CompanyId, context.UserId, SalesDays.Today(time), null, ct).ConfigureAwait(false);
        return v.Scope switch
        {
            SalesDataScope.All => new AnalysisScope(null, false),
            SalesDataScope.Team => new AnalysisScope(v.AgentId ?? -1, true),
            _ => new AnalysisScope(v.AgentId ?? -1, false),
        };
    }
}

internal static class AnalysisMath
{
    public static decimal? Pct(decimal part, decimal whole) => whole == 0m ? null : Indicator.Round(part / whole * 100m, 2);

    /// <summary>Variatia fata de o valoare anterioara, in procente cu o zecimala; null cand cea anterioara e zero.</summary>
    public static decimal? ChangePct(decimal current, decimal previous) =>
        previous == 0m ? null : Indicator.Round((current - previous) / Math.Abs(previous) * 100m, 1);

    public static SalesMarginRow Row(SalesMarginData d, bool margin) => new(d.KeyId, d.Name, d.QtyBase, d.NetAmountRon, margin ? d.CostAmountRon : null,
        margin ? d.NetAmountRon - d.CostAmountRon : null, margin ? Pct(d.NetAmountRon - d.CostAmountRon, d.NetAmountRon) : null,
        margin ? d.ProvisionalCostRon : null, d.CollectedAmountRon, d.RowsCount, d.FinalRows, d.Customers);
}

/// <summary>GroupBy: 1 agent · 2 client · 3 grupa de articole · 4 articol · 5 canal · 6 zona · 7 luna.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReportView)]
public sealed record GetSalesMargin(DateOnly From, DateOnly To, byte GroupBy = 1) : IQuery<SalesMarginReport>;

/// <summary>Exportul CSV al raportului, cu aceleasi coloane ca pe ecran: fara Sales.Report.ViewMargin, costul si marja lipsesc si din fisier (V7-A11).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReportView)]
public sealed record ExportSalesMargin(DateOnly From, DateOnly To, byte GroupBy = 1) : IQuery<string>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReportView)]
public sealed record GetSalesTargets(int Year, int Month) : IQuery<IReadOnlyList<SalesTargetRow>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.TargetManage)]
[Audited("Sales.Target.Save")]
public sealed record SaveSalesTargets(int Year, int Month, IReadOnlyList<SalesTargetInput> Targets) : ICommand<int>;

/// <summary>Tintele lunii din realizatul aceleiasi luni a anului trecut, majorat cu un procent; cele existente raman. Intoarce cate s-au creat.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.TargetManage)]
[Audited("Sales.Target.Generate")]
public sealed record GenerateSalesTargets(int Year, int Month, byte Dimension, decimal GrowthPct) : ICommand<int>;

/// <summary>Jobul zilnic: marcheaza tintele lunii atinse azi si publica TintaDepasita o singura data pe tinta. Intoarce cate.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.TargetManage)]
public sealed record CheckSalesTargets(DateOnly Today) : ICommand<int>;

/// <summary>
/// Jobul zilnic: facturile validate inaintea sumei incasate (R261) o iau din Finante, cu starea care vine din ea. Un lot pe apel; intoarce cate facturi.
/// Auditata, deci jobul o trimite numai cat mai sunt facturi neverificate.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.TargetManage)]
[Audited("Sales.Invoice.CheckCollected")]
public sealed record CheckOlderInvoicesCollected : ICommand<int>
{
    public const int Batch = 1000;
}

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReportView)]
public sealed record GetServiceLevel(DateOnly From, DateOnly To) : IQuery<ServiceLevelReport>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReportView)]
public sealed record GetSalesDashboard : IQuery<SalesDashboard>;

/// <summary>Marja definitiva: randurile lunii date si ale celor dinainte nu isi mai schimba costul (V7 regula 3). Intoarce cate randuri.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.FactReassign)]
[Audited("Sales.Fact.Finalize")]
public sealed record FinalizeSalesFact(int Year, int Month) : ICommand<int>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.FactReassign)]
[Audited("Sales.Fact.Reassign")]
public sealed record ReassignSales(int FromAgentId, int ToAgentId, DateOnly From, DateOnly To, int? PartnerId, string Reason) : ICommand<int>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ExceptionLogView)]
public sealed record ListSalesExceptionLog(DateOnly From, DateOnly To, string? ExceptionCode = null, int? ApprovedBy = null, int? PartnerId = null, int Skip = 0,
    int Take = 200) : IQuery<IReadOnlyList<SalesExceptionRow>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReportView)]
public sealed record GetSalesDocumentTrace(string DocumentType, long DocumentId) : IQuery<SalesDocumentTraceDto>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReportView)]
public sealed record GetSalesOrderLineTrace(long OrderLineId) : IQuery<SalesOrderLineTraceDto>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReportView)]
public sealed record GetReportSettings : IQuery<ReportSettingsDto>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.SettingsManage)]
[Audited("Sales.ReportSettings.Save")]
public sealed record SaveReportSettings(decimal ServiceCompleteTolerancePct, byte ServiceOnTimeLateDays, byte CommissionCalcDay, short InactiveCustomerDays,
    decimal DecliningCustomerPct, decimal ClassAPct, decimal ClassBPct, byte[] RowVersion) : ICommand<SalesSaved>;

internal sealed class GetSalesMarginHandler(ISalesAnalysisStore store, SalesAnalysisAccess access, ICurrentContext context) : IQueryHandler<GetSalesMargin, SalesMarginReport>
{
    public async Task<SalesMarginReport> Handle(GetSalesMargin request, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(cancellationToken).ConfigureAwait(false);
        var groupBy = request.GroupBy is >= 1 and <= 7 ? request.GroupBy : (byte)1;
        var (rows, changes) = await store.GetMarginAsync(context.CompanyId, request.From, request.To, groupBy, scope, cancellationToken).ConfigureAwait(false);
        var margin = access.ShowsMargin;
        var total = new SalesMarginData(null, null, rows.Sum(r => r.QtyBase), rows.Sum(r => r.NetAmountRon), rows.Sum(r => r.CostAmountRon),
            rows.Sum(r => r.ProvisionalCostRon), rows.Sum(r => r.CollectedAmountRon), rows.Sum(r => r.RowsCount), rows.Sum(r => r.FinalRows), 0);
        return new SalesMarginReport(request.From, request.To, groupBy, margin, [.. rows.Select(r => AnalysisMath.Row(r, margin))], AnalysisMath.Row(total, margin),
            margin ? changes : []);
    }
}

internal sealed class ExportSalesMarginHandler(ISalesAnalysisStore store, SalesAnalysisAccess access, ICurrentContext context) : IQueryHandler<ExportSalesMargin, string>
{
    public async Task<string> Handle(ExportSalesMargin request, CancellationToken cancellationToken)
    {
        var report = await new GetSalesMarginHandler(store, access, context)
            .Handle(new GetSalesMargin(request.From, request.To, request.GroupBy), cancellationToken).ConfigureAwait(false);
        var csv = new StringBuilder();
        csv.Append("Denumire;Cantitate;Vânzare netă;Încasat");
        csv.AppendLine(report.ShowsMargin ? ";Cost;Marjă;Marjă %" : string.Empty);
        foreach (var r in report.Rows.Append(report.Total with { Name = "Total" }))
        {
            csv.Append(CsvText.Cell(r.Name ?? "—")).Append(';').Append(Number(r.QtyBase)).Append(';')
                .Append(Number(r.NetAmountRon)).Append(';').Append(Number(r.CollectedAmountRon));
            if (report.ShowsMargin)
            {
                csv.Append(';').Append(Number(r.CostAmountRon ?? 0m)).Append(';').Append(Number(r.MarginRon ?? 0m)).Append(';').Append(Number(r.MarginPct ?? 0m));
            }

            csv.AppendLine();
        }

        return csv.ToString();
    }

    private static string Number(decimal value) => value.ToString("0.00", CultureInfo.GetCultureInfo("ro-RO"));
}

internal sealed class GetSalesTargetsHandler(ISalesAnalysisStore store, SalesAnalysisAccess access, ICurrentContext context)
    : IQueryHandler<GetSalesTargets, IReadOnlyList<SalesTargetRow>>
{
    public async Task<IReadOnlyList<SalesTargetRow>> Handle(GetSalesTargets request, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(cancellationToken).ConfigureAwait(false);
        var rows = await store.GetTargetsAsync(context.CompanyId, request.Year, request.Month, scope, cancellationToken).ConfigureAwait(false);
        return [.. rows.Where(r => r.Measure != 2 || access.ShowsMargin).Select(r => r with { AchievementPct = AnalysisMath.Pct(r.Realized, r.TargetValue) })];
    }
}

internal sealed class SaveSalesTargetsHandler(ISalesAnalysisStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveSalesTargets, int>
{
    public async Task<int> Handle(SaveSalesTargets request, CancellationToken cancellationToken)
    {
        var targets = request.Targets ?? [];
        await store.SaveTargetsAsync(context.CompanyId, request.Year, request.Month, targets, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Target", null, new { request.Year, request.Month, targets.Count });
        return targets.Count;
    }
}

internal sealed class GenerateSalesTargetsHandler(ISalesAnalysisStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<GenerateSalesTargets, int>
{
    public async Task<int> Handle(GenerateSalesTargets request, CancellationToken cancellationToken)
    {
        var created = await store.GenerateTargetsAsync(context.CompanyId, request.Year, request.Month, request.Dimension, request.GrowthPct, context.UserId,
            cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Target", null, new { request.Year, request.Month, request.Dimension, request.GrowthPct, Created = created });
        return created;
    }
}

internal sealed class CheckSalesTargetsHandler(ISalesAnalysisStore store, ICurrentContext context, IOutbox outbox) : ICommandHandler<CheckSalesTargets, int>
{
    public async Task<int> Handle(CheckSalesTargets request, CancellationToken cancellationToken)
    {
        var (year, month) = (request.Today.Year, request.Today.Month);
        var rows = await store.GetTargetsAsync(context.CompanyId, year, month, new AnalysisScope(null, false), cancellationToken).ConfigureAwait(false);
        var marked = 0;
        foreach (var t in rows.Where(r => r.ReachedOn is null && r.TargetValue > 0m && r.Realized >= r.TargetValue))
        {
            if (await store.MarkTargetReachedAsync(context.CompanyId, t.Id, request.Today, cancellationToken).ConfigureAwait(false))
            {
                await outbox.EnqueueAsync(new TintaDepasita(t.Id, t.Dimension, t.DimensionId, t.Measure, year, month)
                    { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
                marked++;
            }
        }

        return marked;
    }
}

internal sealed class CheckOlderInvoicesCollectedHandler(ISalesAnalysisStore store, IOpenItemAllocationQuery allocations, IAuditScope audit, ICurrentContext context)
    : ICommandHandler<CheckOlderInvoicesCollected, int>
{
    public async Task<int> Handle(CheckOlderInvoicesCollected request, CancellationToken cancellationToken)
    {
        var ids = await store.ListUncheckedInvoicesAsync(context.CompanyId, CheckOlderInvoicesCollected.Batch, cancellationToken).ConfigureAwait(false);
        var allocated = await allocations.GetAllocatedAmountsAsync(context.CompanyId, SalesDocumentTypes.Invoice, ids, cancellationToken).ConfigureAwait(false);
        var collected = await store.SetCollectedAsync(context.CompanyId, ids.Select(id => new InvoiceCollected(id, allocated.GetValueOrDefault(id))).ToList(),
            onlyMissing: true, cancellationToken).ConfigureAwait(false);
        audit.Describe(SalesDocumentTypes.Invoice, null, new { Checked = ids.Count, Collected = collected });
        return ids.Count;
    }
}

internal sealed class GetServiceLevelHandler(ISalesAnalysisStore store, SalesAnalysisAccess access, ICurrentContext context) : IQueryHandler<GetServiceLevel, ServiceLevelReport>
{
    public async Task<ServiceLevelReport> Handle(GetServiceLevel request, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(cancellationToken).ConfigureAwait(false);
        await store.RefreshServiceAsync(context.CompanyId, request.From, request.To, cancellationToken).ConfigureAwait(false);
        var (s, lost, customers) = await store.GetServiceLevelAsync(context.CompanyId, request.From, request.To, scope, cancellationToken).ConfigureAwait(false);
        return new ServiceLevelReport(request.From, request.To, s.Lines, s.Otif, s.OnTime, s.Complete, s.PromisedAsRequested, AnalysisMath.Pct(s.Otif, s.Lines),
            AnalysisMath.Pct(s.OnTime, s.Lines), AnalysisMath.Pct(s.Complete, s.Lines), AnalysisMath.Pct(s.DeliveredQty, s.ConfirmedQty), s.LostAmountRon, lost,
            [.. customers.Select(c => new ServiceCustomerRow(c.PartnerId, c.PartnerName, c.Lines, AnalysisMath.Pct(c.Otif, c.Lines), AnalysisMath.Pct(c.DeliveredQty, c.ConfirmedQty)))]);
    }
}

internal sealed class GetSalesDashboardHandler(ISalesAnalysisStore store, SalesAnalysisAccess access, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetSalesDashboard, SalesDashboard>
{
    public async Task<SalesDashboard> Handle(GetSalesDashboard request, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(cancellationToken).ConfigureAwait(false);
        var today = SalesDays.Today(time);
        var source = await store.GetDashboardAsync(context.CompanyId, today, scope, cancellationToken).ConfigureAwait(false);
        var d = source.Data;
        var margin = access.ShowsMargin;
        var target = scope.AgentId is null || scope.Team ? d.TargetValue : d.AgentTargetValue;
        var settings = await store.GetSettingsAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var classes = CustomerClasses.Rank(source.YearCustomers, settings.ClassAPct, settings.ClassBPct, false).ToDictionary(c => c.PartnerId, c => c.Class);
        return new SalesDashboard(today, margin, d.MonthNetRon, margin ? d.MonthNetRon - d.MonthCostRon : null,
            margin ? AnalysisMath.Pct(d.MonthNetRon - d.MonthCostRon, d.MonthNetRon) : null, d.PrevNetRon, margin ? d.PrevNetRon - d.PrevCostRon : null, d.MonthCustomers,
            d.OpenOrders, d.OpenOrdersRon, d.OverdueInvoices, target, target is { } t ? AnalysisMath.Pct(d.MonthNetRon, t) : null,
            [.. source.Months.Select(m => new DashboardMonth(m.PeriodMonth, m.NetAmountRon, margin ? m.NetAmountRon - m.CostAmountRon : null))],
            [.. source.Top.Select(c => new DashboardCustomer(c.PartnerId, c.PartnerName, c.NetAmountRon, margin ? c.NetAmountRon - c.CostAmountRon : null,
                c.PrevYearNetRon, c.PrevYearNetRon > 0m ? AnalysisMath.Pct(c.NetAmountRon - c.PrevYearNetRon, c.PrevYearNetRon) : null,
                classes.GetValueOrDefault(c.PartnerId, "C")))],
            [.. source.Agents.Select(a => new DashboardAgent(a.AgentId, a.AgentName, a.NetAmountRon, a.TargetValue,
                a.TargetValue is { } v && v > 0m ? AnalysisMath.Pct(a.NetAmountRon, v) : null))]);
    }
}

internal sealed class FinalizeSalesFactHandler(ISalesAnalysisStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<FinalizeSalesFact, int>
{
    public async Task<int> Handle(FinalizeSalesFact request, CancellationToken cancellationToken)
    {
        var rows = await store.FinalizeAsync(context.CompanyId, request.Year, request.Month, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Fact", null, new { request.Year, request.Month, Finalized = rows });
        return rows;
    }
}

internal sealed class ReassignSalesHandler(ISalesAnalysisStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<ReassignSales, int>
{
    public async Task<int> Handle(ReassignSales request, CancellationToken cancellationToken)
    {
        var rows = await store.ReassignAsync(context.CompanyId, request.FromAgentId, request.ToAgentId, request.From, request.To, request.PartnerId,
            request.Reason ?? string.Empty, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Fact", null, new { request.FromAgentId, request.ToAgentId, request.From, request.To, request.PartnerId, Rows = rows });
        return rows;
    }
}

internal sealed class ListSalesExceptionLogHandler(ISalesAnalysisStore store, ICurrentContext context)
    : IQueryHandler<ListSalesExceptionLog, IReadOnlyList<SalesExceptionRow>>
{
    public Task<IReadOnlyList<SalesExceptionRow>> Handle(ListSalesExceptionLog request, CancellationToken cancellationToken) =>
        store.ListExceptionsAsync(context.CompanyId, request.From, request.To, request.ExceptionCode, request.ApprovedBy, request.PartnerId, Math.Max(0, request.Skip),
            Math.Clamp(request.Take, 1, 1000), cancellationToken);
}

/// <summary>Drumul documentului in ambele sensuri (V7 3.6): legaturile din Nucleu, datele documentelor de vanzare si partea incasata din Finante.</summary>
internal sealed class GetSalesDocumentTraceHandler(IDocumentLinkService links, ISalesAnalysisStore store, IOpenItemAllocationQuery allocations, ICurrentContext context,
    TimeProvider time) : IQueryHandler<GetSalesDocumentTrace, SalesDocumentTraceDto>
{
    public async Task<SalesDocumentTraceDto> Handle(GetSalesDocumentTrace request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var trail = await links.GetTrailAsync(new DocumentRef(SalesDocumentTypes.Module, request.DocumentType, request.DocumentId), cancellationToken,
            includeInactive: true).ConfigureAwait(false);

        // Un nod pe document: adancimea cea mai mica, parintele de pe calea cea mai scurta si toate legaturile spre el.
        var nodes = new Dictionary<(string, long), (int Depth, DocumentRef? Parent, List<SalesTraceLinkDto> Links)>
        {
            [(request.DocumentType, request.DocumentId)] = (0, null, []),
        };
        AddLinks(nodes, trail.Links, 0);

        // Nota de credit nu are legaturi in Nucleu: drumul in sus trece prin facturile pe care le corecteaza si prin returul ei.
        var creditSources = request.DocumentType is SalesDocumentTypes.Invoice or SalesDocumentTypes.CreditNote
            ? await store.ListCreditSourcesAsync(companyId, request.DocumentId, cancellationToken).ConfigureAwait(false)
            : [];
        var upstream = new List<TrailLink>();
        foreach (var source in creditSources)
        {
            nodes.TryAdd((source.ParentType, source.ParentId), (-1, trail.Document, []));
            var sourceTrail = await links.GetTrailAsync(new DocumentRef(SalesDocumentTypes.Module, source.ParentType, source.ParentId), cancellationToken,
                includeInactive: true).ConfigureAwait(false);
            upstream.AddRange(sourceTrail.Links.Where(l => l.Direction < 0));
        }

        // Aceeasi legatura (aviz – comanda) vine si pe factura, si pe retur: se socoteste o data.
        AddLinks(nodes, upstream.OrderBy(l => l.Depth).DistinctBy(l => (l.Source, l.Dest, l.ConsumptionGroup, l.TransactionTypeId)), -1);

        var (rows, attached) = await store.GetTraceNodesAsync(companyId, [.. nodes.Keys], SalesDays.Today(time), cancellationToken).ConfigureAwait(false);
        foreach (var a in attached)
        {
            // Parintele poate fi pe drum ca factura sau ca nota de credit; nota atasata sta cu un pas mai departe de documentul cerut.
            var parent = nodes.Keys.FirstOrDefault(k => k.Item2 == a.ParentId
                && (k.Item1 == a.ParentType || (a.ParentType == SalesDocumentTypes.Invoice && k.Item1 == SalesDocumentTypes.CreditNote)));

            // Din nota de credit se vad sursele ei, nu si celelalte note ale aceleiasi facturi.
            if (parent != default && nodes.TryGetValue(parent, out var p) && (p.Depth >= 0 || creditSources.Count == 0))
            {
                nodes.TryAdd((a.DocType, a.DocId), (p.Depth < 0 ? p.Depth - 1 : p.Depth + 1, new DocumentRef(SalesDocumentTypes.Module, parent.Item1, parent.Item2), []));
            }
        }

        var data = rows.ToDictionary(d => (d.DocType, d.DocId));
        var result = new List<SalesTraceNodeDto>();
        foreach (var ((type, id), node) in nodes.OrderBy(n => n.Value.Depth))
        {
            var d = data.GetValueOrDefault((type, id));
            decimal? collected = null;
            if (d is not null && type is SalesDocumentTypes.Invoice or SalesDocumentTypes.CreditNote)
            {
                collected = await allocations.GetAllocatedAmountAsync(companyId, SalesDocumentTypes.Invoice, id, cancellationToken).ConfigureAwait(false);
            }

            result.Add(new SalesTraceNodeDto(type, id, node.Depth, node.Parent?.DocumentType, node.Parent?.DocumentId, d?.Number, d?.DocDate, d?.Status, d?.PartnerName,
                d?.ValueRon, d?.ValidatedByName, d?.Pending, [.. node.Links.GroupBy(l => (l.ConsumptionGroup, l.State))
                    .Select(g => new SalesTraceLinkDto(g.Key.ConsumptionGroup, g.Sum(x => x.Qty ?? 0m), g.Any(x => x.Amount is not null) ? g.Sum(x => x.Amount ?? 0m) : null,
                        g.Key.State))],
                collected, IsCancelled(type, d?.Status) || (node.Depth > 0 && node.Links.Count > 0 && node.Links.All(l => l.State == 0))));
        }

        return new SalesDocumentTraceDto(request.DocumentType, request.DocumentId, result);
    }

    /// <summary>Documentul e scos din circuit, dupa starea lui: 9 anulat la toate; 8 stornat la aviz, factura si nota de credit.</summary>
    private static bool IsCancelled(string type, byte? status) => status == 9
        || (status == 8 && type is SalesDocumentTypes.DeliveryNote or SalesDocumentTypes.Invoice or SalesDocumentTypes.CreditNote);

    /// <summary>Pune pe drum legaturile date, in ordinea adancimii; <paramref name="offset"/>: adancimea documentului de la care pornesc.</summary>
    private static void AddLinks(Dictionary<(string, long), (int Depth, DocumentRef? Parent, List<SalesTraceLinkDto> Links)> nodes, IEnumerable<TrailLink> links,
        int offset)
    {
        foreach (var link in links.OrderBy(l => l.Depth))
        {
            var other = link.Direction < 0 ? link.Source : link.Dest;
            var parent = link.Direction < 0 ? link.Dest : link.Source;
            var key = (other.DocumentType, other.DocumentId);
            if (!nodes.TryGetValue(key, out var node))
            {
                node = (offset + (link.Direction < 0 ? -link.Depth : link.Depth), parent, []);
                nodes[key] = node;
            }

            if (node.Parent is { } p && p.DocumentType == parent.DocumentType && p.DocumentId == parent.DocumentId)
            {
                node.Links.Add(new SalesTraceLinkDto(link.ConsumptionGroup, link.Qty, link.Amount, (byte)link.State));
            }
        }
    }
}

internal sealed class GetSalesOrderLineTraceHandler(ISalesAnalysisStore store, IOpenItemAllocationQuery allocations, IPrecisionService precision,
    ICurrentContext context)
    : IQueryHandler<GetSalesOrderLineTrace, SalesOrderLineTraceDto>
{
    public async Task<SalesOrderLineTraceDto> Handle(GetSalesOrderLineTrace request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var (q, invoices) = await store.GetOrderLineAsync(companyId, request.OrderLineId, cancellationToken).ConfigureAwait(false);

        // Partea incasata: alocarea facturii (cu TVA) repartizata pe linie dupa ponderea ei in totalul facturii.
        var collected = 0m;
        var amounts = await precision.ResolveAsync(companyId, null, null, cancellationToken).ConfigureAwait(false);
        foreach (var invoice in invoices.Where(i => i.InvoiceTotalRon > 0m))
        {
            var allocated = await allocations.GetAllocatedAmountAsync(companyId, SalesDocumentTypes.Invoice, invoice.InvoiceId, cancellationToken).ConfigureAwait(false);
            collected += PrecisionRounding.Amount(Math.Min(1m, Math.Abs(allocated) / invoice.InvoiceTotalRon) * invoice.LineValueRon, amounts);
        }

        return new SalesOrderLineTraceDto(q.OrderLineId, q.VariantCode, q.VariantName, q.QuotedQty, q.OrderedQty, q.DeliveredQty, q.ReturnedQty, q.InvoicedQty,
            q.CreditedQty, q.ClosedQty, q.InvoicedRon, collected);
    }
}

internal sealed class GetReportSettingsHandler(ISalesAnalysisStore store, Settings.ISalesSettingsStore settings, ICurrentContext context)
    : IQueryHandler<GetReportSettings, ReportSettingsDto>
{
    public async Task<ReportSettingsDto> Handle(GetReportSettings request, CancellationToken cancellationToken)
    {
        // Randul setarilor se creeaza la prima folosire, ca la celelalte taburi de configurare ale Vanzarilor.
        await settings.EnsureAsync(context.CompanyId, context.UserId, cancellationToken).ConfigureAwait(false);
        return await store.GetSettingsAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class SaveReportSettingsHandler(ISalesAnalysisStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveReportSettings, SalesSaved>
{
    public async Task<SalesSaved> Handle(SaveReportSettings request, CancellationToken cancellationToken)
    {
        var saved = await store.SaveSettingsAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Settings", saved.Id, new
        {
            request.ServiceCompleteTolerancePct, request.ServiceOnTimeLateDays, request.CommissionCalcDay, request.InactiveCustomerDays, request.DecliningCustomerPct,
            request.ClassAPct, request.ClassBPct,
        });
        return saved;
    }
}

/// <summary>Jurnalul de exceptii scris de V1–V6 in tranzactia documentului (V7 6).</summary>
public sealed class SalesExceptionWriter(ISalesAnalysisStore store) : ISalesExceptionWriter
{
    public Task WriteAsync(SalesExceptionDto exception, CancellationToken ct) => store.WriteExceptionAsync(exception, ct);
}

/// <summary>Istoricul de vanzari al clientului pentru CRM si portal (V7 6), in firma curenta.</summary>
public sealed class CustomerSalesQueries(ISalesAnalysisStore store, ICurrentContext context) : ICustomerSalesQueries
{
    public Task<CustomerSalesSummaryDto> GetSummaryAsync(int partnerId, DateOnly from, DateOnly to, CancellationToken ct) =>
        store.GetCustomerSummaryAsync(context.CompanyId, partnerId, from, to, ct);
}
