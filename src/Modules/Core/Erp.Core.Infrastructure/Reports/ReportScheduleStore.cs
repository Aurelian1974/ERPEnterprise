using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Application.Reports;
using Erp.Core.Contracts;

namespace Erp.Core.Infrastructure.Reports;

/// <summary>Programarile rapoartelor prin procedurile core.usp_ReportSchedule_* (NET-06), in tranzactia cererii.</summary>
public sealed class ReportScheduleStore(IDbSession session) : IReportScheduleStore
{
    public async Task<IReadOnlyList<ReportScheduleDto>> ListAsync(int userId, int companyId, int? reportViewId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("core.usp_ReportSchedule_List",
            new { UserId = userId, CompanyId = companyId, ReportViewId = reportViewId }, ct)).ConfigureAwait(false);
        var rows = (await grid.ReadAsync<Row>().ConfigureAwait(false)).ToList();
        var recipients = (await grid.ReadAsync<RecipientRow>().ConfigureAwait(false)).ToLookup(r => r.ScheduleId);
        return [.. rows.Select(r => new ReportScheduleDto(r.Id, r.ReportViewId, r.ViewName, r.ReportCode, r.Frequency, r.RunTime, r.DayOfWeek, r.DayOfMonth,
            (ReportFormat)r.Format, r.SendOnlyIfRows, r.IsActive, Utc(r.NextRunAt), Utc(r.LastRunAt), r.LastStatus, r.LastMessage, Convert.ToBase64String(r.RowVersion),
            [.. recipients[r.Id].Select(x => new ReportRecipientDto(x.UserId, x.DisplayName, x.Email))]))];
    }

    public Task<int> SaveAsync(int userId, int companyId, SaveReportSchedule schedule, TimeOnly runTime, DateTime? nextRunAt, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(Command("core.usp_ReportSchedule_Save", new
        {
            UserId = userId, CompanyId = companyId, schedule.Id, schedule.ReportViewId, schedule.Frequency, RunTime = runTime.ToTimeSpan(), schedule.DayOfWeek,
            schedule.DayOfMonth, Format = (byte)schedule.Format, schedule.SendOnlyIfRows, schedule.IsActive, NextRunAt = nextRunAt,
            RecipientsJson = JsonSerializer.Serialize(schedule.RecipientIds), RowVersion = schedule.RowVersion is null ? null : Convert.FromBase64String(schedule.RowVersion),
        }, ct));

    public Task SetActiveAsync(int userId, int companyId, int id, bool isActive, DateTime? nextRunAt, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("core.usp_ReportSchedule_SetActive",
            new { UserId = userId, CompanyId = companyId, Id = id, IsActive = isActive, NextRunAt = nextRunAt }, ct));

    public Task DeleteAsync(int userId, int companyId, int id, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("core.usp_ReportSchedule_Delete", new { UserId = userId, CompanyId = companyId, Id = id }, ct));

    private static DateTime? Utc(DateTime? value) => value is { } v ? DateTime.SpecifyKind(v, DateTimeKind.Utc) : null;

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record Row(int Id, int ReportViewId, string ViewName, string ReportCode, byte Frequency, string RunTime, byte? DayOfWeek, byte? DayOfMonth, byte Format,
        bool SendOnlyIfRows, bool IsActive, DateTime? NextRunAt, DateTime? LastRunAt, byte? LastStatus, string? LastMessage, byte[] RowVersion);

    private sealed record RecipientRow(int ScheduleId, int UserId, string DisplayName, string? Email);
}
