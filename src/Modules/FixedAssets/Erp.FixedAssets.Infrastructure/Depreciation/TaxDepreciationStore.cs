using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Depreciation;

namespace Erp.FixedAssets.Infrastructure.Depreciation;

/// <summary>Contabil vs fiscal (fa.usp_TaxDepreciation_Year peste fa.vw_TaxDepreciationDifferences), citire in sesiunea curenta.</summary>
public sealed class TaxDepreciationStore(IDbSession session) : ITaxDepreciationStore
{
    public async Task<IReadOnlyList<TaxDepreciationRow>> YearAsync(int companyId, int year, int throughMonth, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<Row>(new CommandDefinition("fa.usp_TaxDepreciation_Year",
            new { CompanyId = companyId, Year = year, ThroughMonth = (byte)throughMonth }, session.Transaction, commandType: CommandType.StoredProcedure,
            cancellationToken: ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new TaxDepreciationRow(r.AssetId, r.InventoryNumber, r.Name, r.AssetGroupId, r.AssetGroupCode, r.AssetGroupName,
            DateOnly.FromDateTime(r.PeriodMonth), r.BookAmount, r.TaxAmount, r.MonthlyCap, r.NonDeductibleShare))];
    }

    public Task<decimal> TaxableReserveAsync(int companyId, int year, int throughMonth, CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<decimal>(new CommandDefinition("fa.usp_TaxDepreciation_TaxableReserve",
            new { CompanyId = companyId, Year = year, ThroughMonth = (byte)throughMonth }, session.Transaction, commandType: CommandType.StoredProcedure,
            cancellationToken: ct));

    public Task<FiscalDisposalValues> DisposalsAsync(int companyId, int year, int throughMonth, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<FiscalDisposalValues>(new CommandDefinition("fa.usp_TaxDepreciation_Disposals",
            new { CompanyId = companyId, Year = year, ThroughMonth = (byte)throughMonth }, session.Transaction, commandType: CommandType.StoredProcedure,
            cancellationToken: ct));

    private sealed record Row(long AssetId, string InventoryNumber, string Name, int AssetGroupId, string AssetGroupCode, string AssetGroupName,
        DateTime PeriodMonth, decimal BookAmount, decimal TaxAmount, decimal? MonthlyCap, decimal? NonDeductibleShare);
}
