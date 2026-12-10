using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Reports;

namespace Erp.FixedAssets.Infrastructure.Reports;

/// <summary>Rapoartele partii M3 (fa.usp_AssetReport_DepreciationMonth, _FullyDepreciated), citiri in sesiunea curenta.</summary>
public sealed class DepreciationReportStore(IDbSession session) : IDepreciationReportStore
{
    public async Task<IReadOnlyList<DepreciationMonthRow>> DepreciationMonthAsync(int companyId, DateOnly periodMonth, string bookCode, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<DepreciationMonthRow>(Command("fa.usp_AssetReport_DepreciationMonth",
            new { CompanyId = companyId, PeriodMonth = periodMonth.ToDateTime(TimeOnly.MinValue), BookCode = bookCode }, ct)).ConfigureAwait(false)];

    public async Task<IReadOnlyList<FullyDepreciatedRow>> FullyDepreciatedAsync(int companyId, string bookCode, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<Row>(Command("fa.usp_AssetReport_FullyDepreciated", new { CompanyId = companyId, BookCode = bookCode }, ct))
            .ConfigureAwait(false);
        return [.. rows.Select(r => new FullyDepreciatedRow(r.Id, r.InventoryNumber, r.Name, r.AssetGroupCode,
            r.CommissioningDate is { } c ? DateOnly.FromDateTime(c) : null, r.LastDepreciatedMonth is { } m ? DateOnly.FromDateTime(m) : null, r.Gross,
            r.Depreciation, r.LocationName, r.ResponsibleName))];
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record Row(long Id, string InventoryNumber, string Name, string AssetGroupCode, DateTime? CommissioningDate, DateTime? LastDepreciatedMonth,
        decimal Gross, decimal Depreciation, string? LocationName, string? ResponsibleName);
}
