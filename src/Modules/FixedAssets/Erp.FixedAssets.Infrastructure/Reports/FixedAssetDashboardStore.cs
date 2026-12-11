using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Reports;

namespace Erp.FixedAssets.Infrastructure.Reports;

/// <summary>Tabloul de bord al mijloacelor fixe (fa.usp_Dashboard; pasul M7.7a).</summary>
public sealed class FixedAssetDashboardStore(IDbSession session) : IFixedAssetDashboardStore
{
    public async Task<FixedAssetDashboardDto> GetAsync(int companyId, DateOnly asOf, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(new CommandDefinition("fa.usp_Dashboard",
            new { CompanyId = companyId, AsOf = asOf.ToDateTime(TimeOnly.MinValue) }, session.Transaction, commandType: CommandType.StoredProcedure,
            cancellationToken: ct)).ConfigureAwait(false);
        var k = await grid.ReadSingleAsync<KpiRow>().ConfigureAwait(false);
        var groups = await grid.ReadAsync<FixedAssetDashboardGroupDto>().ConfigureAwait(false);
        var months = await grid.ReadAsync<MonthRow>().ConfigureAwait(false);
        var t = await grid.ReadSingleAsync<TodoRow>().ConfigureAwait(false);
        return new FixedAssetDashboardDto(asOf,
            new FixedAssetDashboardKpisDto(k.AssetCount, k.Gross, k.Net, k.WearPercent, k.MonthDepreciation, k.RunStatus, k.ConstructionCount,
                k.ConstructionAmount, k.InUseValue, k.InUsePersons),
            [.. groups],
            [.. months.Select(m => new FixedAssetDashboardMonthDto(DateOnly.FromDateTime(m.PeriodMonth), m.Amount, m.IsEstimate, m.Planned))],
            new FixedAssetDashboardTodoDto(null, t.AwaitingCommissioning, t.UnconfirmedTransfers, t.UnconfirmedInUse, t.OpenHandovers, t.WarrantiesExpiring,
                t.FullyDepreciated, t.OpenCountNumber, t.OpenCountId, t.ContractsExpiring));
    }

    private sealed record KpiRow(int AssetCount, decimal Gross, decimal Net, decimal? WearPercent, decimal MonthDepreciation, byte? RunStatus,
        int ConstructionCount, decimal ConstructionAmount, decimal InUseValue, int InUsePersons);

    private sealed record MonthRow(DateTime PeriodMonth, decimal Amount, bool IsEstimate, decimal Planned);

    private sealed record TodoRow(int AwaitingCommissioning, int UnconfirmedTransfers, int UnconfirmedInUse, int OpenHandovers, int WarrantiesExpiring,
        int FullyDepreciated, string? OpenCountNumber, long? OpenCountId, int ContractsExpiring);
}
