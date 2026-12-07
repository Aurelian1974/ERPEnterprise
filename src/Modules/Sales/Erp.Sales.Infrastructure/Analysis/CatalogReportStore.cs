using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Sales.Application.Analysis;

namespace Erp.Sales.Infrastructure.Analysis;

/// <summary>Rapoartele din catalogul V7 prin sales.usp_Report_OrderBook, _CustomerSales, _CustomerActivity, _PriceHistory si _Promotions.</summary>
public sealed class CatalogReportStore(IDbSession session) : ISalesCatalogReportStore
{
    public async Task<IReadOnlyList<OrderBookData>> GetOrderBookAsync(int companyId, AnalysisScope scope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var rows = await session.Connection.QueryAsync<OrderBookRowData>(Command("sales.usp_Report_OrderBook",
            new { CompanyId = companyId, scope.AgentId, scope.Team }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new OrderBookData(r.OrderId, r.Number, AnalysisStore.Day(r.DocDate), r.PartnerId, r.PartnerName, r.AgentName, r.OpenLines,
            r.OpenAmountRon, AnalysisStore.Day(r.NextDate), r.CreditHold, r.AdvanceHold))];
    }

    public async Task<IReadOnlyList<CustomerSalesData>> GetCustomerSalesAsync(int companyId, DateOnly from, DateOnly to, AnalysisScope scope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return [.. await session.Connection.QueryAsync<CustomerSalesData>(Command("sales.usp_Report_CustomerSales",
            new { CompanyId = companyId, From = AnalysisStore.Date(from), To = AnalysisStore.Date(to), scope.AgentId, scope.Team }, ct)).ConfigureAwait(false)];
    }

    public async Task<IReadOnlyList<CustomerActivityData>> GetCustomerActivityAsync(int companyId, DateOnly from, DateOnly to, AnalysisScope scope,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var rows = await session.Connection.QueryAsync<ActivityRowData>(Command("sales.usp_Report_CustomerActivity",
            new { CompanyId = companyId, From = AnalysisStore.Date(from), To = AnalysisStore.Date(to), scope.AgentId, scope.Team }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new CustomerActivityData(r.PartnerId, r.PartnerName, AnalysisStore.Day(r.LastOrderDate), AnalysisStore.Day(r.LastInvoiceDate),
            r.NetAmountRon, r.PrevNetAmountRon))];
    }

    public async Task<IReadOnlyList<PriceHistoryData>> GetPriceHistoryAsync(int companyId, int partnerId, DateOnly from, DateOnly to, int? itemVariantId,
        int? priceListId, DateOnly today, AnalysisScope scope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var rows = await session.Connection.QueryAsync<PriceRowData>(Command("sales.usp_Report_PriceHistory", new
        {
            CompanyId = companyId, PartnerId = partnerId, From = AnalysisStore.Date(from), To = AnalysisStore.Date(to), ItemVariantId = itemVariantId,
            PriceListId = priceListId, Today = AnalysisStore.Date(today), scope.AgentId, scope.Team,
        }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new PriceHistoryData(AnalysisStore.Day(r.DocDate), r.InvoiceId, r.Number, r.ItemVariantId, r.VariantCode, r.VariantName,
            r.QtyBase, r.CurrencyCode, r.UnitPrice, r.NetPriceRon, r.ListPriceNow))];
    }

    public async Task<IReadOnlyList<PromotionData>> GetPromotionsAsync(int companyId, DateOnly from, DateOnly to, AnalysisScope scope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return [.. await session.Connection.QueryAsync<PromotionData>(Command("sales.usp_Report_Promotions",
            new { CompanyId = companyId, From = AnalysisStore.Date(from), To = AnalysisStore.Date(to), scope.AgentId, scope.Team }, ct)).ConfigureAwait(false)];
    }

    public async Task<IReadOnlyList<SalesDocumentFound>> FindDocumentAsync(int companyId, string documentType, string number, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<FoundRow>(Command("sales.usp_Document_FindByNumber",
            new { CompanyId = companyId, DocType = new DbString { Value = documentType, IsAnsi = true, Length = 40 }, Number = number }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new SalesDocumentFound(r.DocId, r.Number, AnalysisStore.Day(r.DocDate), r.PartnerName))];
    }

    public async Task<IReadOnlyList<LotTraceData>> GetLotTraceAsync(int companyId, string lotCode, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<LotRow>(Command("sales.usp_Lot_Trace", new { CompanyId = companyId, LotCode = lotCode }, ct))
            .ConfigureAwait(false);
        return [.. rows.Select(r => new LotTraceData(r.DeliveryNoteId, r.DeliveryNoteNumber, AnalysisStore.Day(r.DocDate), r.PartnerId, r.PartnerName, r.ItemVariantId,
            r.VariantCode, r.VariantName, r.LotCode, AnalysisStore.Day(r.ExpiryDate), r.QtyBase, r.OrderId, r.OrderNumber, r.Invoices, r.Returns))];
    }

    private sealed record FoundRow(long DocId, string? Number, DateTime DocDate, string? PartnerName);

    private sealed record LotRow(long DeliveryNoteId, string? DeliveryNoteNumber, DateTime DocDate, int PartnerId, string PartnerName, int ItemVariantId,
        string VariantCode, string VariantName, string? LotCode, DateTime? ExpiryDate, decimal QtyBase, long? OrderId, string? OrderNumber, string? Invoices,
        string? Returns);

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record OrderBookRowData(long OrderId, string? Number, DateTime DocDate, int PartnerId, string PartnerName, string? AgentName, int OpenLines,
        decimal OpenAmountRon, DateTime? NextDate, bool CreditHold, bool AdvanceHold);

    private sealed record ActivityRowData(int PartnerId, string PartnerName, DateTime? LastOrderDate, DateTime? LastInvoiceDate, decimal NetAmountRon,
        decimal PrevNetAmountRon);

    private sealed record PriceRowData(DateTime DocDate, long InvoiceId, string? Number, int ItemVariantId, string VariantCode, string VariantName, decimal QtyBase,
        string CurrencyCode, decimal UnitPrice, decimal NetPriceRon, decimal? ListPriceNow);
}
