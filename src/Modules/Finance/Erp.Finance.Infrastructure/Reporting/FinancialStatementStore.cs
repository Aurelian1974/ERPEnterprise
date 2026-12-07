using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application.Reporting;
using Erp.Finance.Domain;

namespace Erp.Finance.Infrastructure.Reporting;

/// <summary>Situatiile financiare prin fin.usp_FinancialStatement_Save, _Get, _Transition, _GetFile, _ConfirmCategory, _SetManualValue si corelatiile.</summary>
public sealed class FinancialStatementStore(IDbSession session) : IFinancialStatementStore
{
    public Task<int> SaveAsync(int companyId, int year, byte kind, byte category, string? variant, bool isBalanced, IReadOnlyList<StatementLine> lines,
        IReadOnlyList<StatementCheck> checks, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(Command("fin.usp_FinancialStatement_Save", new
        {
            CompanyId = companyId, Year = (short)year, Kind = kind, Category = category, Variant = variant, IsBalanced = isBalanced, UserId = userId,
            Lines = JsonSerializer.Serialize(lines.Select(l => new
            {
                formCode = l.FormCode, rowCode = l.RowCode, label = l.Label, sortOrder = l.SortOrder, isTotal = l.IsTotal, currentYear = l.CurrentYear, priorYear = l.PriorYear,
            })),
            Checks = JsonSerializer.Serialize(checks.Select(c => new
            {
                code = c.Code, description = c.Description, leftValue = c.LeftValue, rightValue = c.RightValue, passed = c.Passed,
            })),
        }, ct));

    public async Task<FinancialStatementDto?> GetAsync(int companyId, int year, byte kind, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fin.usp_FinancialStatement_Get", new { CompanyId = companyId, Year = (short)year, Kind = kind }, ct))
            .ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<Header>().ConfigureAwait(false);
        var lines = (await grid.ReadAsync<(string FormCode, string RowCode, string Label, bool IsTotal, decimal? CurrentYear, decimal? PriorYear)>().ConfigureAwait(false))
            .Select(l => new StatementLineDto(l.FormCode, l.RowCode, l.Label, l.IsTotal, Money.Format(l.CurrentYear), Money.Format(l.PriorYear))).ToList();
        var checks = (await grid.ReadAsync<(string Code, string Description, decimal LeftValue, decimal RightValue, bool Passed)>().ConfigureAwait(false))
            .Select(c => new StatementCheckDto(c.Code, c.Description, Money.Format(c.LeftValue), Money.Format(c.RightValue), c.Passed)).ToList();
        var manual = (await grid.ReadAsync<(string ElementCode, decimal Amount, string Reason)>().ConfigureAwait(false))
            .Select(m => new StatementManualValueDto(m.ElementCode, Money.Format(m.Amount), m.Reason)).ToList();
        return h is null ? null : new FinancialStatementDto(h.Id, h.Year, h.Kind, h.EntityCategory, h.CategoryConfirmed, h.Variant, h.FailedChecks, h.Status,
            h.IsBalanced, h.CalculatedAt, h.GeneratedAt, h.SubmittedAt, h.RegistrationNumber, h.FileName, h.RowVersion, lines, checks, manual);
    }

    public Task<byte[]> TransitionAsync(int companyId, int year, byte kind, byte[] rowVersion, string action, string? fileName, byte[]? content,
        string? registrationNumber, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("fin.usp_FinancialStatement_Transition", new
        {
            CompanyId = companyId, Year = (short)year, Kind = kind, RowVersion = rowVersion, Action = action, FileName = fileName, FileContent = content,
            RegistrationNumber = registrationNumber, UserId = userId,
        }, ct));

    public async Task<(string FileName, byte[] Content)?> GetFileAsync(int companyId, int year, byte kind, CancellationToken ct) =>
        await session.Connection.QuerySingleOrDefaultAsync<(string FileName, byte[] Content)?>(Command("fin.usp_FinancialStatement_GetFile",
            new { CompanyId = companyId, Year = (short)year, Kind = kind }, ct)).ConfigureAwait(false);

    public Task<byte[]> ConfirmCategoryAsync(int companyId, int year, byte kind, byte category, byte[] rowVersion, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("fin.usp_FinancialStatement_ConfirmCategory", new
        {
            CompanyId = companyId, Year = (short)year, Kind = kind, Category = category, RowVersion = rowVersion, UserId = userId,
        }, ct));

    public Task<byte[]> SetManualValueAsync(int companyId, int year, byte kind, string elementCode, decimal? amount, string? reason, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("fin.usp_FinancialStatement_SetManualValue", new
        {
            CompanyId = companyId, Year = (short)year, Kind = kind, ElementCode = elementCode, Amount = amount, Reason = reason, UserId = userId,
        }, ct));

    public async Task<IReadOnlyList<StatementCorrelation>> CorrelationsAsync(string variant, DateOnly onDate, CancellationToken ct) =>
        (await session.Connection.QueryAsync<StatementCorrelation>(Command("fin.usp_StatementCorrelation_List", new { Variant = variant, OnDate = onDate.ToDateTime(TimeOnly.MinValue) }, ct))
            .ConfigureAwait(false)).ToList();

    private CommandDefinition Command(string name, object? parameters, CancellationToken ct) =>
        new(name, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record Header(int Id, short Year, byte Kind, byte EntityCategory, bool CategoryConfirmed, string? Variant, int FailedChecks, byte Status,
        bool IsBalanced, DateTime CalculatedAt, DateTime? GeneratedAt, DateTime? SubmittedAt, string? RegistrationNumber, string? FileName, byte[] RowVersion);
}
