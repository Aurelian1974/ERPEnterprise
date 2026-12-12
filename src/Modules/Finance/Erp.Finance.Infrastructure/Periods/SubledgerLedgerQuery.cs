using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Periods;

namespace Erp.Finance.Infrastructure.Periods;

/// <summary>
/// Soldurile contabile pe cheie si cont si cauzele diferentelor, pentru concordantele modulelor (C3 3.4; Stocuri S7 3.3), prin
/// fin.usp_SubledgerLedger_Balances si fin.usp_SubledgerLedger_Causes.
/// </summary>
public sealed class SubledgerLedgerQuery(IDbSession session) : ISubledgerLedgerQuery
{
    private CommandDefinition Command(string name, object parameters, CancellationToken ct) =>
        new(name, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    public async Task<IReadOnlyList<LedgerAccountBalance>> GetBalancesAsync(int companyId, DateOnly asOf, IReadOnlyList<string> roles, CancellationToken ct) =>
        (await session.Connection.QueryAsync<LedgerAccountBalance>(Command("fin.usp_SubledgerLedger_Balances", new
        {
            CompanyId = companyId, AsOf = asOf.ToDateTime(TimeOnly.MinValue), Roles = string.Join(',', roles),
        }, ct)).ConfigureAwait(false)).ToList();

    public async Task<IReadOnlyList<LedgerEmployeeBalance>> GetEmployeeBalancesAsync(int companyId, DateOnly asOf, IReadOnlyList<string> roles,
        CancellationToken ct) =>
        (await session.Connection.QueryAsync<LedgerEmployeeBalance>(Command("fin.usp_SubledgerLedger_EmployeeBalances", new
        {
            CompanyId = companyId, AsOf = asOf.ToDateTime(TimeOnly.MinValue), Roles = string.Join(',', roles),
        }, ct)).ConfigureAwait(false)).ToList();

    public async Task<IReadOnlyList<LedgerCause>> GetCausesAsync(int companyId, DateOnly asOf, IReadOnlyList<string> roles, IReadOnlyList<string> eventTypes,
        CancellationToken ct) =>
        (await session.Connection.QueryAsync<(int KeyId, byte Kind, string? AccountCode, string DocumentRef, DateTime AccountingDate, decimal Amount)>(Command(
            "fin.usp_SubledgerLedger_Causes", new
            {
                CompanyId = companyId, AsOf = asOf.ToDateTime(TimeOnly.MinValue), Roles = string.Join(',', roles), EventTypes = string.Join(',', eventTypes),
            }, ct)).ConfigureAwait(false))
        .Select(c => new LedgerCause(c.KeyId, c.Kind, c.AccountCode, c.DocumentRef, DateOnly.FromDateTime(c.AccountingDate), c.Amount))
        .ToList();
}
