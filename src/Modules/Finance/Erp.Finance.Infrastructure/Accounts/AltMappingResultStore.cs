using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application.Accounts;
using Erp.Finance.Domain;

namespace Erp.Finance.Infrastructure.Accounts;

/// <summary>
/// Rezultatele maparii prin fin.usp_AltMapping_Months, _Unmapped, fin.usp_AltChartPeriod_SetFrozen si coada recalcularii prin
/// fin.usp_AltMappingRequest_Create, _RunNext, _Fail, _List (NET-06).
/// </summary>
public sealed class AltMappingResultStore(IDbSession session) : IAltMappingResultStore
{
    public async Task<IReadOnlyList<AltMonthDto>> MonthsAsync(int chartId, DateOnly from, DateOnly to, CancellationToken ct) =>
        (await session.Connection.QueryAsync<(int CompanyId, short Year, byte Month, int LineCount, bool IsFrozen)>(Command("fin.usp_AltMapping_Months", new
        {
            ChartId = chartId, From = Day(from), To = Day(to),
        }, ct)).ConfigureAwait(false)).Select(m => new AltMonthDto(m.CompanyId, m.Year, m.Month, m.LineCount, m.IsFrozen)).ToList();

    public async Task<AltMappingRequestDto> CreateRequestAsync(int chartId, int companyId, DateOnly from, DateOnly to, int userId, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<RequestRow>(Command("fin.usp_AltMappingRequest_Create", new
        {
            ChartId = chartId, CompanyId = companyId, From = Day(from), To = Day(to), UserId = userId,
        }, ct)).ConfigureAwait(false);
        return row.ToDto([]);
    }

    public async Task<AltMappingStepDto> RunNextAsync(int requestId, int userId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<StepRow>(Command("fin.usp_AltMappingRequest_RunNext", new { RequestId = requestId, UserId = userId }, ct,
            StepTimeoutSeconds))
            .ConfigureAwait(false);
        return new AltMappingStepDto(r.Finished, r.CompanyId, r.PeriodYear, r.PeriodMonth, r.MonthStatus == 2, r.LineCount, r.UnmappedCount);
    }

    public Task FailRequestAsync(int requestId, string message, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("fin.usp_AltMappingRequest_Fail", new { RequestId = requestId, ErrorMessage = message, UserId = userId }, ct));

    public async Task<IReadOnlyList<AltMappingRequestDto>> RequestsAsync(int? chartId, int? requestId, bool openOnly, int top, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fin.usp_AltMappingRequest_List", new
        {
            ChartId = chartId, RequestId = requestId, OpenOnly = openOnly, Top = top,
        }, ct)).ConfigureAwait(false);
        var rows = (await grid.ReadAsync<RequestRow>().ConfigureAwait(false)).ToList();
        var skipped = (await grid.ReadAsync<(int RequestId, int CompanyId, short Year, byte Month)>().ConfigureAwait(false))
            .ToLookup(m => m.RequestId, m => new AltSkippedMonthDto(m.CompanyId, m.Year, m.Month));
        return rows.Select(r => r.ToDto(skipped[r.Id].ToList())).ToList();
    }

    public Task SetFrozenAsync(int chartId, int companyId, int year, int month, bool frozen, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("fin.usp_AltChartPeriod_SetFrozen", new
        {
            ChartId = chartId, CompanyId = companyId, PeriodYear = (short)year, PeriodMonth = (byte)month, Frozen = frozen, UserId = userId,
        }, ct));

    public async Task<IReadOnlyList<UnmappedAccountDto>> UnmappedAsync(int chartId, int companyId, DateOnly from, DateOnly to, CancellationToken ct) =>
        (await session.Connection.QueryAsync<(int AccountId, string Code, string Name, decimal Debit, decimal Credit, int LineCount)>(Command(
            "fin.usp_AltMapping_Unmapped", new { ChartId = chartId, CompanyId = companyId, From = Day(from), To = Day(to) }, ct)).ConfigureAwait(false))
        .Select(u => new UnmappedAccountDto(u.AccountId, u.Code, u.Name, Money.Format(u.Debit), Money.Format(u.Credit), u.LineCount)).ToList();

    private sealed record RequestRow(int Id, int ChartId, int CompanyId, DateTime FromDate, DateTime ToDate, byte Status, int MonthsTotal, int MonthsDone,
        int MonthsSkipped, int LineCount, string? ErrorMessage, DateTime? StartedAt, DateTime? FinishedAt, DateTime CreatedAt)
    {
        public AltMappingRequestDto ToDto(IReadOnlyList<AltSkippedMonthDto> skipped) =>
            new(Id, ChartId, CompanyId, DateOnly.FromDateTime(FromDate), DateOnly.FromDateTime(ToDate), (AltMappingRequestStatus)Status, MonthsTotal, MonthsDone,
                MonthsSkipped, LineCount, ErrorMessage, Utc(StartedAt), Utc(FinishedAt), DateTime.SpecifyKind(CreatedAt, DateTimeKind.Utc), skipped);

        private static DateTime? Utc(DateTime? value) => value is { } v ? DateTime.SpecifyKind(v, DateTimeKind.Utc) : null;
    }

    private sealed record StepRow(bool Finished, int? CompanyId, short? PeriodYear, byte? PeriodMonth, byte MonthStatus, int LineCount, int UnmappedCount);

    private static DateTime Day(DateOnly day) => day.ToDateTime(TimeOnly.MinValue);

    /// <summary>O luna mare (C1-A10: 2 milioane de linii, sub 5 minute) depaseste timpul implicit al comenzii; pasul jobului are 15 minute.</summary>
    private const int StepTimeoutSeconds = 900;

    private CommandDefinition Command(string name, object? parameters, CancellationToken ct, int? timeout = null) =>
        new(name, parameters, session.Transaction, timeout, CommandType.StoredProcedure, cancellationToken: ct);
}
