using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.FixedAssets.Application.Depreciation;

namespace Erp.FixedAssets.Infrastructure.Depreciation;

/// <summary>Contabil vs fiscal (fa.usp_TaxDepreciation_Year peste fa.vw_TaxDepreciationDifferences), citire in sesiunea curenta.</summary>
public sealed class TaxDepreciationStore(IDbSession session) : ITaxDepreciationStore
{
    public async Task<IReadOnlyList<TaxDepreciationRow>> YearAsync(int companyId, int year, int throughMonth, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<TaxDepreciationRow>(session.Proc("fa.usp_TaxDepreciation_Year",
            new { CompanyId = companyId, Year = year, ThroughMonth = (byte)throughMonth }, ct)).ConfigureAwait(false);
        return [.. rows];
    }

    public Task<decimal> TaxableReserveAsync(int companyId, int year, int throughMonth, CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<decimal>(session.Proc("fa.usp_TaxDepreciation_TaxableReserve",
            new { CompanyId = companyId, Year = year, ThroughMonth = (byte)throughMonth }, ct));

    public Task<FiscalDisposalValues> DisposalsAsync(int companyId, int year, int throughMonth, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<FiscalDisposalValues>(session.Proc("fa.usp_TaxDepreciation_Disposals",
            new { CompanyId = companyId, Year = year, ThroughMonth = (byte)throughMonth }, ct));
}
