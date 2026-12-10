using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Depreciation;

namespace Erp.FixedAssets.Infrastructure.Depreciation;

/// <summary>Planul de amortizare (fa.usp_DepreciationPlan_Inputs, fa.usp_DepreciationSchedule_Replace, _Get), in tranzactia sesiunii.</summary>
public sealed class DepreciationPlanStore(IDbSession session) : IDepreciationPlanStore
{
    public async Task<IReadOnlyList<DepreciationPlanBookData>> InputsAsync(int companyId, IReadOnlyCollection<long> assetIds, bool onlyMissing,
        CancellationToken ct, DateOnly? effectiveMonth = null)
    {
        ArgumentNullException.ThrowIfNull(assetIds);
        var ids = new DataTable();
        ids.Columns.Add("Id", typeof(long));
        foreach (var id in assetIds.Distinct())
        {
            ids.Rows.Add(id);
        }

        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_DepreciationPlan_Inputs", new
        {
            CompanyId = companyId, AssetIds = ids.AsTableValuedParameter("fa.AssetIdList"), OnlyMissing = onlyMissing,
            EffectiveMonth = effectiveMonth?.ToDateTime(TimeOnly.MinValue),
        }, ct)).ConfigureAwait(false);
        var rows = (await grid.ReadAsync<InputRow>().ConfigureAwait(false)).ToList();
        var readings = (await grid.ReadAsync<ReadingRow>().ConfigureAwait(false))
            .ToLookup(r => r.AssetId, r => new UsageMonth(DateOnly.FromDateTime(r.PeriodMonth), r.Units));
        return [.. rows.Select(r => new DepreciationPlanBookData(r.AssetBookId, r.AssetId, r.BookCode, r.AssetStatus, r.Method, r.DegressiveCoefficients,
            r.AcceleratedFirstYearPct, r.SwitchToLinear, r.RoundingMode, r.StartConvention, r.UsefulLifeMonths, r.PriorDepreciationMonths, Date(r.DepreciationStart),
            r.SalvageValue, r.IsSuspended, r.UnitsTotal, r.GrossValue, r.AccumulatedDepreciation, r.Impairment, r.DepreciatedMonths, r.UnitsUsed,
            Date(r.LastDepreciatedMonth), Date(r.OpeningMonth), r.Method == 4 ? [.. readings[r.AssetId]] : null, effectiveMonth, r.PlannedBeforeEffect, r.PlannedMonthsBeforeEffect))];
    }

    public async Task<int> ReplaceAsync(int companyId, int userId, IReadOnlyList<DepreciationPlanReplacement> plans, string? sourceDocumentType,
        long? sourceDocumentId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plans);
        var books = new DataTable();
        books.Columns.Add("AssetBookId", typeof(long));
        books.Columns.Add("FromMonth", typeof(DateTime));
        var rows = new DataTable();
        rows.Columns.Add("AssetBookId", typeof(long));
        rows.Columns.Add("PeriodMonth", typeof(DateTime));
        rows.Columns.Add("MonthNo", typeof(short));
        rows.Columns.Add("OpeningNet", typeof(decimal));
        rows.Columns.Add("Amount", typeof(decimal));
        rows.Columns.Add("ClosingNet", typeof(decimal));
        rows.Columns.Add("MethodPhase", typeof(byte));
        rows.Columns.Add("IsSuspended", typeof(bool));
        rows.Columns.Add("Units", typeof(decimal));
        foreach (var plan in plans)
        {
            books.Rows.Add(plan.AssetBookId, plan.FromMonth.ToDateTime(TimeOnly.MinValue));
            foreach (var r in plan.Rows)
            {
                rows.Rows.Add(plan.AssetBookId, r.PeriodMonth.ToDateTime(TimeOnly.MinValue), checked((short)r.MonthNo), r.OpeningNet, r.Amount, r.ClosingNet,
                    (byte)r.Phase, r.IsSuspended, r.Units is { } u ? u : DBNull.Value);
            }
        }

        return await session.Connection.ExecuteScalarAsync<int>(Command("fa.usp_DepreciationSchedule_Replace", new
        {
            CompanyId = companyId, UserId = userId, Books = books.AsTableValuedParameter("fa.DepreciationPlanBookList"),
            Rows = rows.AsTableValuedParameter("fa.DepreciationScheduleRowList"), SourceDocumentType = sourceDocumentType, SourceDocumentId = sourceDocumentId,
        }, ct)).ConfigureAwait(false);
    }

    public async Task<(IReadOnlyList<DepreciationScheduleRecord> Rows, IReadOnlyList<DepreciationPlanVersionRecord> Versions)> GetAsync(int companyId,
        long assetId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_DepreciationSchedule_Get", new { CompanyId = companyId, AssetId = assetId }, ct))
            .ConfigureAwait(false);
        var rows = (await grid.ReadAsync<ScheduleRowData>().ConfigureAwait(false)).Select(r => new DepreciationScheduleRecord(r.BookCode,
            DateOnly.FromDateTime(r.PeriodMonth), r.MonthNo, r.PlanVersion, r.OpeningNet, r.Amount, r.ClosingNet, r.MethodPhase, r.IsSuspended, r.Units,
            r.Realized)).ToList();
        var versions = (await grid.ReadAsync<VersionRow>().ConfigureAwait(false)).Select(v => new DepreciationPlanVersionRecord(v.BookCode, v.PlanVersion,
            DateOnly.FromDateTime(v.FromMonth), DateOnly.FromDateTime(v.ToMonth), v.Months, v.Amount, DateTime.SpecifyKind(v.CreatedAt, DateTimeKind.Utc),
            v.SourceDocumentType, v.SourceDocumentId, v.HasCurrentRows)).ToList();
        return (rows, versions);
    }

    private static DateOnly? Date(DateTime? date) => date is { } d ? DateOnly.FromDateTime(d) : null;

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record InputRow(long AssetBookId, long AssetId, string BookCode, byte AssetStatus, byte Method, string? DegressiveCoefficients,
        decimal? AcceleratedFirstYearPct, bool SwitchToLinear, byte RoundingMode, byte StartConvention, short UsefulLifeMonths, short PriorDepreciationMonths,
        DateTime? DepreciationStart, decimal SalvageValue, bool IsSuspended, decimal? UnitsTotal, decimal GrossValue, decimal AccumulatedDepreciation,
        decimal Impairment, int DepreciatedMonths, decimal UnitsUsed, DateTime? LastDepreciatedMonth, DateTime? OpeningMonth, decimal PlannedBeforeEffect,
        int PlannedMonthsBeforeEffect);

    private sealed record ReadingRow(long AssetId, DateTime PeriodMonth, decimal Units);

    private sealed record ScheduleRowData(string BookCode, DateTime PeriodMonth, short MonthNo, int PlanVersion, decimal OpeningNet, decimal Amount,
        decimal ClosingNet, byte MethodPhase, bool IsSuspended, decimal? Units, decimal? Realized);

    private sealed record VersionRow(string BookCode, int PlanVersion, DateTime FromMonth, DateTime ToMonth, int Months, decimal Amount, DateTime CreatedAt,
        string? SourceDocumentType, long? SourceDocumentId, bool HasCurrentRows);
}
