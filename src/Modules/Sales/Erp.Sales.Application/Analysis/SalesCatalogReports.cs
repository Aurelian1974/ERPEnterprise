using Erp.Core.Contracts;
using Erp.Sales.Application.DeliveryNotes;
using Erp.Sales.Application.Pricing;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.Analysis;

// Vanzari V7 (02.03, V7 10): rapoartele din catalog in afara celor din V7.1 — comenzile deschise (order book), livrat nefacturat, clientii ABC, clientii
// inactivi si in scadere, istoricul preturilor pe client, promotiile si discounturile. Toate respecta vizibilitatea datelor (V7 regula 6); costul si marja
// apar doar cu Sales.Report.ViewMargin.

public sealed record OrderBookRow(long OrderId, string? Number, DateOnly DocDate, int PartnerId, string PartnerName, string? AgentName, int OpenLines,
    decimal OpenAmountRon, DateOnly? NextDate, bool IsLate, bool CreditHold, bool AdvanceHold);

public sealed record OrderBookReport(DateOnly Today, IReadOnlyList<OrderBookRow> Rows, decimal OpenAmountRon, int LateOrders, int BlockedOrders);

public sealed record OrderBookData(long OrderId, string? Number, DateOnly DocDate, int PartnerId, string PartnerName, string? AgentName, int OpenLines,
    decimal OpenAmountRon, DateOnly? NextDate, bool CreditHold, bool AdvanceHold);

/// <summary>Treapta de vechime a livratului nefacturat: 1 pana la 15 zile · 2 16–30 · 3 31–60 · 4 peste 60.</summary>
public sealed record AgeBucketRow(byte Bucket, int Notes, decimal NetAmountRon);

public sealed record DeliveredNotInvoicedReport(DateOnly Today, IReadOnlyList<UninvoicedDeliveryDto> Rows, IReadOnlyList<AgeBucketRow> Buckets, decimal NetAmountRon,
    int PastMonthNotes);

public sealed record CustomerSalesData(int PartnerId, string PartnerName, decimal NetAmountRon, decimal CostAmountRon);

public sealed record CustomerAbcRow(int PartnerId, string PartnerName, decimal NetAmountRon, decimal? MarginRon, decimal SharePct, decimal CumulativePct, string Class);

public sealed record CustomerAbcReport(DateOnly From, DateOnly To, decimal ClassAPct, decimal ClassBPct, bool ShowsMargin, IReadOnlyList<CustomerAbcRow> Rows,
    decimal NetAmountRon, int ClassA, int ClassB, int ClassC);

public sealed record CustomerActivityData(int PartnerId, string PartnerName, DateOnly? LastOrderDate, DateOnly? LastInvoiceDate, decimal NetAmountRon,
    decimal PrevNetAmountRon);

public sealed record CustomerActivityRow(int PartnerId, string PartnerName, DateOnly? LastOrderDate, DateOnly? LastInvoiceDate, int? DaysInactive,
    decimal NetAmountRon, decimal PrevNetAmountRon, decimal? ChangePct, bool IsInactive, bool IsDeclining);

public sealed record CustomerActivityReport(DateOnly From, DateOnly To, short InactiveCustomerDays, decimal DecliningCustomerPct, IReadOnlyList<CustomerActivityRow> Rows);

public sealed record PriceHistoryData(DateOnly DocDate, long InvoiceId, string? Number, int ItemVariantId, string VariantCode, string VariantName, decimal QtyBase,
    string CurrencyCode, decimal UnitPrice, decimal NetPriceRon, decimal? ListPriceNow);

public sealed record PriceHistoryRow(DateOnly DocDate, long InvoiceId, string? Number, int ItemVariantId, string VariantCode, string VariantName, decimal QtyBase,
    string CurrencyCode, decimal UnitPrice, decimal NetPriceRon, decimal? ListPriceNow, decimal? DiffPct);

public sealed record PriceHistoryReport(int PartnerId, DateOnly From, DateOnly To, int? PriceListId, IReadOnlyList<PriceHistoryRow> Rows);

public sealed record PromotionData(int DiscountRuleId, string Code, string Name, bool IsPromotion, int Documents, decimal DiscountAmountRon, decimal NetAmountRon,
    decimal CostAmountRon);

public sealed record PromotionRow(int DiscountRuleId, string Code, string Name, bool IsPromotion, int Documents, decimal DiscountAmountRon, decimal NetAmountRon,
    decimal? MarginRon, decimal? MarginPct);

public sealed record PromotionsReport(DateOnly From, DateOnly To, bool ShowsMargin, IReadOnlyList<PromotionRow> Rows, decimal DiscountAmountRon, decimal NetAmountRon);

/// <summary>Accesul la date al rapoartelor din catalog (sales.usp_Report_OrderBook, _CustomerSales, _CustomerActivity, _PriceHistory, _Promotions).</summary>
public interface ISalesCatalogReportStore
{
    Task<IReadOnlyList<OrderBookData>> GetOrderBookAsync(int companyId, AnalysisScope scope, CancellationToken ct);

    Task<IReadOnlyList<CustomerSalesData>> GetCustomerSalesAsync(int companyId, DateOnly from, DateOnly to, AnalysisScope scope, CancellationToken ct);

    Task<IReadOnlyList<CustomerActivityData>> GetCustomerActivityAsync(int companyId, DateOnly from, DateOnly to, AnalysisScope scope, CancellationToken ct);

    Task<IReadOnlyList<PriceHistoryData>> GetPriceHistoryAsync(int companyId, int partnerId, DateOnly from, DateOnly to, int? itemVariantId, int? priceListId,
        DateOnly today, AnalysisScope scope, CancellationToken ct);

    Task<IReadOnlyList<PromotionData>> GetPromotionsAsync(int companyId, DateOnly from, DateOnly to, AnalysisScope scope, CancellationToken ct);

    /// <summary>sales.usp_Document_FindByNumber.</summary>
    Task<IReadOnlyList<SalesDocumentFound>> FindDocumentAsync(int companyId, string documentType, string number, CancellationToken ct);

    /// <summary>sales.usp_Lot_Trace.</summary>
    Task<IReadOnlyList<LotTraceData>> GetLotTraceAsync(int companyId, string lotCode, CancellationToken ct);
}

/// <summary>Comenzile confirmate nelivrate integral, cu valoarea ramasa, data promisa si blocajele.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReportView)]
public sealed record GetOrderBook : IQuery<OrderBookReport>;

/// <summary>Avizele nefacturate (V4 3.9), pe trepte de vechime.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReportView)]
public sealed record GetDeliveredNotInvoiced : IQuery<DeliveredNotInvoicedReport>;

/// <summary>Vanzarea pe client cu procentul cumulat si clasa A/B/C (pragurile ClassAPct, ClassBPct).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReportView)]
public sealed record GetCustomerAbc(DateOnly From, DateOnly To) : IQuery<CustomerAbcReport>;

/// <summary>Clientii fara comanda de InactiveCustomerDays si cei cu scadere peste DecliningCustomerPct fata de aceeasi perioada a anului trecut.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReportView)]
public sealed record GetCustomerActivity(DateOnly From, DateOnly To) : IQuery<CustomerActivityReport>;

/// <summary>Pretul net facturat pe varianta pentru un client, in timp, fata de lista curenta a clientului.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReportView)]
public sealed record GetCustomerPriceHistory(int PartnerId, DateOnly From, DateOnly To, int? ItemVariantId = null) : IQuery<PriceHistoryReport>;

/// <summary>Discounturile acordate pe regula, cu vanzarea si marja generate.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReportView)]
public sealed record GetPromotionsReport(DateOnly From, DateOnly To) : IQuery<PromotionsReport>;

internal sealed class SalesCatalogReportHandlers(ISalesCatalogReportStore store, ISalesAnalysisStore analysis, IDeliveryNoteStore notes, IPriceEngine prices,
    SalesAnalysisAccess access, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetOrderBook, OrderBookReport>, IQueryHandler<GetDeliveredNotInvoiced, DeliveredNotInvoicedReport>,
      IQueryHandler<GetCustomerAbc, CustomerAbcReport>, IQueryHandler<GetCustomerActivity, CustomerActivityReport>,
      IQueryHandler<GetCustomerPriceHistory, PriceHistoryReport>, IQueryHandler<GetPromotionsReport, PromotionsReport>
{
    public async Task<OrderBookReport> Handle(GetOrderBook request, CancellationToken cancellationToken)
    {
        var today = SalesDays.Today(time);
        var scope = await access.ScopeAsync(cancellationToken).ConfigureAwait(false);
        var rows = (await store.GetOrderBookAsync(context.CompanyId, scope, cancellationToken).ConfigureAwait(false))
            .Select(d => new OrderBookRow(d.OrderId, d.Number, d.DocDate, d.PartnerId, d.PartnerName, d.AgentName, d.OpenLines, d.OpenAmountRon, d.NextDate,
                d.NextDate is { } next && next < today, d.CreditHold, d.AdvanceHold)).ToList();
        return new OrderBookReport(today, rows, rows.Sum(r => r.OpenAmountRon), rows.Count(r => r.IsLate), rows.Count(r => r.CreditHold || r.AdvanceHold));
    }

    public async Task<DeliveredNotInvoicedReport> Handle(GetDeliveredNotInvoiced request, CancellationToken cancellationToken)
    {
        var today = SalesDays.Today(time);
        var rows = await notes.GetUninvoicedAsync(context.CompanyId, null, today, today, context.UserId, cancellationToken).ConfigureAwait(false);
        var buckets = rows.GroupBy(r => Bucket(r.AgeDays)).OrderBy(g => g.Key)
            .Select(g => new AgeBucketRow(g.Key, g.Count(), g.Sum(r => r.NetAmountRon))).ToList();
        return new DeliveredNotInvoicedReport(today, rows, buckets, rows.Sum(r => r.NetAmountRon), rows.Count(r => r.AlertKind == 2));
    }

    public async Task<CustomerAbcReport> Handle(GetCustomerAbc request, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(cancellationToken).ConfigureAwait(false);
        var settings = await analysis.GetSettingsAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var data = await store.GetCustomerSalesAsync(context.CompanyId, request.From, request.To, scope, cancellationToken).ConfigureAwait(false);
        var rows = CustomerClasses.Rank(data, settings.ClassAPct, settings.ClassBPct, access.ShowsMargin);
        return new CustomerAbcReport(request.From, request.To, settings.ClassAPct, settings.ClassBPct, access.ShowsMargin, rows, data.Sum(d => d.NetAmountRon),
            rows.Count(r => r.Class == "A"), rows.Count(r => r.Class == "B"), rows.Count(r => r.Class == "C"));
    }

    public async Task<CustomerActivityReport> Handle(GetCustomerActivity request, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(cancellationToken).ConfigureAwait(false);
        var settings = await analysis.GetSettingsAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var today = SalesDays.Today(time);
        var reference = request.To < today ? request.To : today;
        var data = await store.GetCustomerActivityAsync(context.CompanyId, request.From, request.To, scope, cancellationToken).ConfigureAwait(false);
        var rows = data.Select(d => CustomerClasses.Activity(d, reference, settings.InactiveCustomerDays, settings.DecliningCustomerPct))
            .Where(r => r.IsInactive || r.IsDeclining).OrderByDescending(r => r.IsInactive).ThenByDescending(r => r.PrevNetAmountRon - r.NetAmountRon)
            .ThenBy(r => r.PartnerName, StringComparer.Ordinal).ToList();
        return new CustomerActivityReport(request.From, request.To, settings.InactiveCustomerDays, settings.DecliningCustomerPct, rows);
    }

    public async Task<PriceHistoryReport> Handle(GetCustomerPriceHistory request, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(cancellationToken).ConfigureAwait(false);
        var listId = await prices.ResolvePriceListAsync(context.CompanyId, request.PartnerId, "RON", cancellationToken).ConfigureAwait(false);
        var data = await store.GetPriceHistoryAsync(context.CompanyId, request.PartnerId, request.From, request.To, request.ItemVariantId, listId,
            SalesDays.Today(time), scope, cancellationToken).ConfigureAwait(false);
        return new PriceHistoryReport(request.PartnerId, request.From, request.To, listId, [.. data.Select(d => new PriceHistoryRow(d.DocDate, d.InvoiceId, d.Number,
            d.ItemVariantId, d.VariantCode, d.VariantName, d.QtyBase, d.CurrencyCode, d.UnitPrice, d.NetPriceRon, d.ListPriceNow,
            d.ListPriceNow is { } list and > 0m ? AnalysisMath.Pct(d.NetPriceRon - list, list) : null))]);
    }

    public async Task<PromotionsReport> Handle(GetPromotionsReport request, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(cancellationToken).ConfigureAwait(false);
        var margin = access.ShowsMargin;
        var data = await store.GetPromotionsAsync(context.CompanyId, request.From, request.To, scope, cancellationToken).ConfigureAwait(false);
        return new PromotionsReport(request.From, request.To, margin, [.. data.Select(d => new PromotionRow(d.DiscountRuleId, d.Code, d.Name, d.IsPromotion,
            d.Documents, d.DiscountAmountRon, d.NetAmountRon, margin ? d.NetAmountRon - d.CostAmountRon : null,
            margin ? AnalysisMath.Pct(d.NetAmountRon - d.CostAmountRon, d.NetAmountRon) : null))], data.Sum(d => d.DiscountAmountRon), data.Sum(d => d.NetAmountRon));
    }

    private static byte Bucket(int ageDays) => ageDays switch
    {
        <= 15 => 1,
        <= 30 => 2,
        <= 60 => 3,
        _ => 4,
    };
}

/// <summary>Clasele ABC si semnele de inactivitate / scadere ale clientilor (V7 3.8).</summary>
public static class CustomerClasses
{
    /// <summary>
    /// Clientii cu vanzare pozitiva, descrescator: clasa A pana la ClassAPct cumulat (inclusiv clientul care trece pragul), B pana la ClassBPct, apoi C.
    /// Clientii cu vanzare neta zero sau negativa (doar retururi) sunt C, la coada.
    /// </summary>
    public static IReadOnlyList<CustomerAbcRow> Rank(IReadOnlyList<CustomerSalesData> data, decimal classAPct, decimal classBPct, bool showsMargin)
    {
        ArgumentNullException.ThrowIfNull(data);
        var positive = data.Where(d => d.NetAmountRon > 0m).Sum(d => d.NetAmountRon);
        var rows = new List<CustomerAbcRow>(data.Count);
        decimal cumulative = 0m, before = 0m;
        foreach (var d in data.OrderByDescending(d => d.NetAmountRon).ThenBy(d => d.PartnerId))
        {
            var share = d.NetAmountRon > 0m && positive > 0m ? Math.Round(d.NetAmountRon / positive * 100m, 2, MidpointRounding.AwayFromZero) : 0m;
            string cls;
            if (d.NetAmountRon <= 0m || positive <= 0m)
            {
                cls = "C";
            }
            else
            {
                cumulative += d.NetAmountRon;
                cls = before < classAPct ? "A" : before < classBPct ? "B" : "C";
                before = cumulative / positive * 100m;
            }

            rows.Add(new CustomerAbcRow(d.PartnerId, d.PartnerName, d.NetAmountRon, showsMargin ? d.NetAmountRon - d.CostAmountRon : null, share,
                positive > 0m ? Math.Round(cumulative / positive * 100m, 2, MidpointRounding.AwayFromZero) : 0m, cls));
        }

        return rows;
    }

    /// <summary>
    /// Inactiv: ultima comanda confirmata sau factura (cea mai recenta) e mai veche de InactiveCustomerDays fata de ziua de referinta. In scadere: anul
    /// trecut a cumparat, iar vanzarea din perioada a scazut cu cel putin DecliningCustomerPct.
    /// </summary>
    public static CustomerActivityRow Activity(CustomerActivityData d, DateOnly reference, short inactiveDays, decimal decliningPct)
    {
        ArgumentNullException.ThrowIfNull(d);
        DateOnly? last = d.LastOrderDate is { } o && (d.LastInvoiceDate is not { } i || o >= i) ? o : d.LastInvoiceDate;
        int? days = last is { } l ? reference.DayNumber - l.DayNumber : null;
        decimal? change = d.PrevNetAmountRon > 0m ? AnalysisMath.Pct(d.NetAmountRon - d.PrevNetAmountRon, d.PrevNetAmountRon) : null;
        return new CustomerActivityRow(d.PartnerId, d.PartnerName, d.LastOrderDate, d.LastInvoiceDate, days, d.NetAmountRon, d.PrevNetAmountRon, change,
            days is null || days > inactiveDays, change is { } c && c <= -decliningPct);
    }
}
