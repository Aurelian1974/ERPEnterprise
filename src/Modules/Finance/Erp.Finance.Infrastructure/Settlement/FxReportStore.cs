using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Finance.Application.Fx;
using Erp.Finance.Contracts.Settlement;

namespace Erp.Finance.Infrastructure.Settlement;

/// <summary>Rapoartele multivaluta prin fin.usp_FxDifference_List, fin.usp_FxDifference_Totals si fin.usp_FxExposure_Report (NET-06).</summary>
public sealed class FxReportStore(IDbSession session) : IFxReportStore
{
    public async Task<IReadOnlyList<FxDifferenceRow>> DifferencesAsync(FxDifferenceFilter filter, bool all, CancellationToken ct)
    {
        Task<IEnumerable<Row>> Page(Row? last, int take) => session.Connection.QueryAsync<Row>(session.Proc("fin.usp_FxDifference_List", new
        {
            filter.CompanyId, filter.From, filter.To, filter.Source, filter.CurrencyCode, filter.PartnerId, filter.Search, AfterDate = last?.DifferenceDate,
            AfterId = last?.Id, Take = take,
        }, ct));
        var rows = await KeysetPages.ReadAsync<Row>(all, Page).ConfigureAwait(false);
        return [.. rows.Select(r => new FxDifferenceRow(r.Id, r.DifferenceDate, r.Source, r.PartnerId, r.PartnerName, (PartnerRole?)r.Role, r.OpenItemId,
            r.DocumentNo, r.AllocationId, r.CounterDocumentNo, r.AccountCode, r.CounterAccountCode, r.CurrencyCode.Trim(), r.ForeignAmount, r.CarryingAmountRon,
            r.SettlementAmountRon, r.DifferenceRon, r.GlAccountCode, r.IsIndexed, r.IsReversal, r.IsCorrection))];
    }

    public async Task<IReadOnlyList<FxAccountTotalRow>> DifferenceTotalsAsync(FxDifferenceFilter filter, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<FxAccountTotalRow>(session.Proc("fin.usp_FxDifference_Totals", new
        {
            filter.CompanyId, filter.From, filter.To, filter.Source, filter.CurrencyCode, filter.PartnerId, filter.Search,
        }, ct)).ConfigureAwait(false)];

    public async Task<IReadOnlyList<FxExposureRow>> ExposureAsync(int companyId, DateOnly asOf, bool includeAdvances, CancellationToken ct) =>
        (await session.Connection.QueryAsync<(byte Category, string CurrencyCode, string Name, string? Description, DateOnly? DueDate, decimal Amount,
            decimal CarryingAmountRon)>(session.Proc("fin.usp_FxExposure_Report", new { CompanyId = companyId, AsOf = asOf, IncludeAdvances = includeAdvances }, ct))
            .ConfigureAwait(false))
        .Select(r => new FxExposureRow(r.Category, r.CurrencyCode.Trim(), r.Name, r.Description, r.DueDate, r.Amount,
            r.CarryingAmountRon)).ToList();

    private sealed record Row(long Id, DateOnly DifferenceDate, byte Source, int? PartnerId, string? PartnerName, byte? Role, long? OpenItemId, string? DocumentNo,
        long? AllocationId, string? CounterDocumentNo, string? AccountCode, string? CounterAccountCode, string CurrencyCode, decimal ForeignAmount,
        decimal CarryingAmountRon, decimal SettlementAmountRon, decimal DifferenceRon, string GlAccountCode, bool IsIndexed, bool IsReversal, bool IsCorrection);
}
