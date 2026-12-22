using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.FixedAssets.Application.Reports;

namespace Erp.FixedAssets.Infrastructure.Reports;

/// <summary>Rapoartele partii M2 (fa.usp_AssetReport_*), citiri in sesiunea curenta.</summary>
public sealed class AssetReportStore(IDbSession session) : IAssetReportStore
{
    public async Task<IReadOnlyList<AssetWithoutCommissioningRow>> WithoutCommissioningAsync(int companyId, DateOnly today, int minAgeDays, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<AssetWithoutCommissioningRow>(session.Proc("fa.usp_AssetReport_WithoutCommissioning",
            new { CompanyId = companyId, Today = today, MinAgeDays = minAgeDays }, ct)).ConfigureAwait(false);
        return [.. rows];
    }

    public async Task<IReadOnlyList<ExpiringWarrantyDto>> WarrantyExpiringAsync(int companyId, DateOnly today, int days, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ExpiringWarrantyDto>(session.Proc("fa.usp_AssetReport_WarrantyExpiring",
            new { CompanyId = companyId, Today = today, Days = days }, ct)).ConfigureAwait(false);
        return [.. rows];
    }

    public async Task<IReadOnlyList<AssetIntakeSummaryRow>> IntakesAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<AssetIntakeSummaryRow>(session.Proc("fa.usp_AssetReport_Intakes", new
        {
            CompanyId = companyId, DateFrom = from, DateTo = to,
        }, ct)).ConfigureAwait(false)];
}
