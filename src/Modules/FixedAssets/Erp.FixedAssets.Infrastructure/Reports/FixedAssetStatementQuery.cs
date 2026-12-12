using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Infrastructure.Reports;

/// <summary>Situatia activelor imobilizate pe conturi pentru formularul F40 al Finantelor (fa.usp_Report_FixedAssetStatement; 02.15 M7 6; pasul M7.5).</summary>
public sealed class FixedAssetStatementQuery(IDbSession session) : IFixedAssetStatementQuery
{
    public async Task<IReadOnlyList<FixedAssetStatementRowDto>> GetAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<FixedAssetStatementRowDto>(new CommandDefinition("fa.usp_Report_FixedAssetStatement",
            new
            {
                CompanyId = companyId,
                FromMonth = new DateTime(from.Year, from.Month, 1, 0, 0, 0, DateTimeKind.Unspecified),
                ToMonth = new DateTime(to.Year, to.Month, 1, 0, 0, 0, DateTimeKind.Unspecified),
            },
            session.Transaction, 120, CommandType.StoredProcedure, cancellationToken: ct))];

    public async Task<IReadOnlyList<FixedAssetScrapDto>> GetScrapByCostCenterAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<FixedAssetScrapDto>(new CommandDefinition("fa.usp_Report_FixedAssetScrap",
            new
            {
                CompanyId = companyId,
                FromMonth = new DateTime(from.Year, from.Month, 1, 0, 0, 0, DateTimeKind.Unspecified),
                ToMonth = new DateTime(to.Year, to.Month, 1, 0, 0, 0, DateTimeKind.Unspecified),
            },
            session.Transaction, 120, CommandType.StoredProcedure, cancellationToken: ct))];
}
