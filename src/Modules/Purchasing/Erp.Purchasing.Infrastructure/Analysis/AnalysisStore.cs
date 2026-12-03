using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Analysis;

namespace Erp.Purchasing.Infrastructure.Analysis;

/// <summary>Analiza achizitiilor si tabloul de bord (purch.usp_Analysis_*, usp_Dashboard_Get pe purch.vw_PurchaseFact), 02.04 A7.4.</summary>
public sealed class PurchaseAnalysisStore(IDbSession session) : IPurchaseAnalysisStore
{
    private static DateTime At(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    private static DateOnly? Day(DateTime? d) => d is { } v ? DateOnly.FromDateTime(v) : null;

    public async Task<IReadOnlyList<SpendData>> GetSpendAsync(int companyId, DateOnly from, DateOnly to, byte groupBy, int? buyerId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<SpendData>(Command("purch.usp_Analysis_Spend", new
        {
            CompanyId = companyId, From = At(from), To = At(to), GroupBy = groupBy, BuyerId = buyerId,
        }, ct)).ConfigureAwait(false)];

    public async Task<PriceHistoryDto> GetPriceHistoryAsync(int companyId, int itemVariantId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("purch.usp_Analysis_PriceHistory", new
        {
            CompanyId = companyId, ItemVariantId = itemVariantId, From = At(from), To = At(to),
        }, ct)).ConfigureAwait(false);
        var points = (await grid.ReadAsync<PointRow>().ConfigureAwait(false)).Select(p => new PricePoint(DateOnly.FromDateTime(p.FactDate), (byte)p.FactType, p.PartnerId,
            p.PartnerName, p.DocType, p.DocId, p.QtyBase, p.UnitPriceRon, p.UnitCostRon)).ToList();
        var refs = (await grid.ReadAsync<RefRow>().ConfigureAwait(false)).Select(r => new PriceReference(r.Source, r.PartnerId, r.PartnerName, r.CurrencyCode.Trim(), r.UnitPrice,
            r.MinQty, DateOnly.FromDateTime(r.Since))).ToList();
        return new PriceHistoryDto(itemVariantId, points, refs);
    }

    public async Task<IReadOnlyList<DependencyRow>> GetDependencyAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<DependencyRow>(Command("purch.usp_Analysis_Dependency", new { CompanyId = companyId, From = At(from), To = At(to) }, ct))
            .ConfigureAwait(false)];

    public async Task<(DashboardKpis Kpis, IReadOnlyList<DashboardAlert> Alerts)> GetDashboardAsync(int companyId, DateOnly today, int? buyerId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("purch.usp_Dashboard_Get", new { CompanyId = companyId, Today = At(today), BuyerId = buyerId }, ct))
            .ConfigureAwait(false);
        var kpis = await grid.ReadSingleAsync<DashboardKpis>().ConfigureAwait(false);
        var alerts = (await grid.ReadAsync<AlertRow>().ConfigureAwait(false)).Select(a => new DashboardAlert((byte)a.Kind, a.PartnerId, a.PartnerName, a.DocType, a.DocId, a.Number,
            Day(a.Date), a.Detail)).ToList();
        return (kpis, alerts);
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, 120, CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record PointRow(DateTime FactDate, int FactType, int PartnerId, string PartnerName, string DocType, long DocId, decimal QtyBase, decimal UnitPriceRon,
        decimal? UnitCostRon);

    private sealed record RefRow(string Source, int PartnerId, string PartnerName, string CurrencyCode, decimal UnitPrice, decimal MinQty, DateTime Since);

    private sealed record AlertRow(int Kind, int PartnerId, string PartnerName, string? DocType, long? DocId, string? Number, DateTime? Date, string? Detail);
}
