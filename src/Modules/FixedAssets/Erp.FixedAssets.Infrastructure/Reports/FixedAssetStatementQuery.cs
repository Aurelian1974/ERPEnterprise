using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Infrastructure.Reports;

/// <summary>Situatia activelor imobilizate pe conturi pentru formularul F40 al Finantelor (fa.usp_Report_FixedAssetStatement; 02.15 M7 6; pasul M7.5).</summary>
public sealed class FixedAssetStatementQuery(IDbSession session) : IFixedAssetStatementQuery
{
    public async Task<IReadOnlyList<FixedAssetStatementRowDto>> GetAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<FixedAssetStatementRowDto>(session.Proc("fa.usp_Report_FixedAssetStatement",
            new
            {
                CompanyId = companyId,
                FromMonth = new DateOnly(from.Year, from.Month, 1),
                ToMonth = new DateOnly(to.Year, to.Month, 1),
            }, ct, commandTimeout: 120))];

    public async Task<IReadOnlyList<FixedAssetScrapDto>> GetScrapByCostCenterAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<FixedAssetScrapDto>(session.Proc("fa.usp_Report_FixedAssetScrap",
            new
            {
                CompanyId = companyId,
                FromMonth = new DateOnly(from.Year, from.Month, 1),
                ToMonth = new DateOnly(to.Year, to.Month, 1),
            }, ct, commandTimeout: 120))];
}
