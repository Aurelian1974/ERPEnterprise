using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Sales.Application.Analysis;

namespace Erp.Sales.Infrastructure.Analysis;

/// <summary>Rapoartele din catalogul V7 prin sales.usp_Report_OrderBook, _CustomerSales, _CustomerActivity, _PriceHistory si _Promotions.</summary>
public sealed class CatalogReportStore(IDbSession session) : ISalesCatalogReportStore
{
    public async Task<IReadOnlyList<OrderBookData>> GetOrderBookAsync(int companyId, AnalysisScope scope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var rows = await session.Connection.QueryAsync<OrderBookData>(session.Proc("sales.usp_Report_OrderBook",
            new { CompanyId = companyId, scope.AgentId, scope.Team }, ct)).ConfigureAwait(false);
        return [.. rows];
    }

    public async Task<IReadOnlyList<CustomerSalesData>> GetCustomerSalesAsync(int companyId, DateOnly from, DateOnly to, AnalysisScope scope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return [.. await session.Connection.QueryAsync<CustomerSalesData>(session.Proc("sales.usp_Report_CustomerSales",
            new { CompanyId = companyId, From = from, To = to, scope.AgentId, scope.Team }, ct)).ConfigureAwait(false)];
    }

    public async Task<IReadOnlyList<CustomerActivityData>> GetCustomerActivityAsync(int companyId, DateOnly from, DateOnly to, AnalysisScope scope,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var rows = await session.Connection.QueryAsync<CustomerActivityData>(session.Proc("sales.usp_Report_CustomerActivity",
            new { CompanyId = companyId, From = from, To = to, scope.AgentId, scope.Team }, ct)).ConfigureAwait(false);
        return [.. rows];
    }

    public async Task<IReadOnlyList<PriceHistoryData>> GetPriceHistoryAsync(int companyId, int partnerId, DateOnly from, DateOnly to, int? itemVariantId,
        int? priceListId, DateOnly today, AnalysisScope scope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var rows = await session.Connection.QueryAsync<PriceHistoryData>(session.Proc("sales.usp_Report_PriceHistory", new
        {
            CompanyId = companyId, PartnerId = partnerId, From = from, To = to, ItemVariantId = itemVariantId,
            PriceListId = priceListId, Today = today, scope.AgentId, scope.Team,
        }, ct)).ConfigureAwait(false);
        return [.. rows];
    }

    public async Task<IReadOnlyList<PromotionData>> GetPromotionsAsync(int companyId, DateOnly from, DateOnly to, AnalysisScope scope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return [.. await session.Connection.QueryAsync<PromotionData>(session.Proc("sales.usp_Report_Promotions",
            new { CompanyId = companyId, From = from, To = to, scope.AgentId, scope.Team }, ct)).ConfigureAwait(false)];
    }

    public async Task<IReadOnlyList<SalesDocumentFound>> FindDocumentAsync(int companyId, string documentType, string number, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<FoundRow>(session.Proc("sales.usp_Document_FindByNumber",
            new { CompanyId = companyId, DocType = new DbString { Value = documentType, IsAnsi = true, Length = 40 }, Number = number }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new SalesDocumentFound(r.DocId, r.Number, r.DocDate, r.PartnerName))];
    }

    public async Task<IReadOnlyList<LotTraceData>> GetLotTraceAsync(int companyId, string lotCode, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<LotTraceData>(session.Proc("sales.usp_Lot_Trace", new { CompanyId = companyId, LotCode = lotCode }, ct))
            .ConfigureAwait(false);
        return [.. rows];
    }

    private sealed record FoundRow(long DocId, string? Number, DateOnly DocDate, string? PartnerName);
}
