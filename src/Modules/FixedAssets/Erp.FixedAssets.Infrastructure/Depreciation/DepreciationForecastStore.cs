using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Depreciation;

namespace Erp.FixedAssets.Infrastructure.Depreciation;

/// <summary>Proiectia amortizarii (fa.usp_DepreciationForecast) si data PIF estimata (fa.usp_Construction_SetEstimatedCommissioning).</summary>
public sealed class DepreciationForecastStore(IDbSession session) : IDepreciationForecastStore
{
    public async Task<(IReadOnlyList<ForecastPlanRow> Plans, IReadOnlyList<ForecastConstruction> Constructions)> LoadAsync(int companyId, string bookCode,
        DateOnly fromMonth, DateOnly toMonth, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_DepreciationForecast", new
        {
            CompanyId = companyId, BookCode = bookCode, FromMonth = fromMonth.ToDateTime(TimeOnly.MinValue), ToMonth = toMonth.ToDateTime(TimeOnly.MinValue),
        }, ct)).ConfigureAwait(false);
        var plans = (await grid.ReadAsync<PlanRow>().ConfigureAwait(false))
            .Select(p => new ForecastPlanRow(DateOnly.FromDateTime(p.PeriodMonth), p.AssetGroupId, p.AssetGroupCode, p.AssetGroupName, p.CostCenterId,
                p.CostCenterCode, p.Amount)).ToList();
        var constructions = (await grid.ReadAsync<ConstructionRow>().ConfigureAwait(false))
            .Select(c => new ForecastConstruction(c.ConstructionId, c.Number, c.Name,
                c.EstimatedCommissioningDate is { } estimated ? DateOnly.FromDateTime(estimated) : null, c.OpenAmount,
                c.AssetGroupId, c.AssetGroupCode, c.AssetGroupName, c.DefaultLifeMonths, c.MinLifeYears, c.MaxLifeYears, c.Method, c.DegressiveCoefficients,
                c.AcceleratedFirstYearPct, c.SwitchToLinear, c.RoundingMode, c.StartConvention)).ToList();
        return (plans, constructions);
    }

    public Task SetEstimatedCommissioningAsync(int companyId, int userId, long constructionId, DateOnly? date, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("fa.usp_Construction_SetEstimatedCommissioning", new
        {
            CompanyId = companyId, UserId = userId, Id = constructionId, EstimatedCommissioningDate = date?.ToDateTime(TimeOnly.MinValue),
        }, ct));

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record PlanRow(DateTime PeriodMonth, int AssetGroupId, string AssetGroupCode, string AssetGroupName, int? CostCenterId, string? CostCenterCode,
        decimal Amount);

    private sealed record ConstructionRow(long ConstructionId, string Number, string Name, DateTime? EstimatedCommissioningDate, decimal OpenAmount,
        int AssetGroupId, string AssetGroupCode, string AssetGroupName, short? DefaultLifeMonths, decimal? MinLifeYears, decimal? MaxLifeYears, byte Method,
        string? DegressiveCoefficients, decimal? AcceleratedFirstYearPct, bool SwitchToLinear, byte RoundingMode, byte StartConvention);
}
