using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Finance.Application.Reporting;
using Erp.Finance.Contracts.Reporting;
using Erp.Finance.Domain.Reporting;

namespace Erp.Finance.Infrastructure.Reporting;

/// <summary>Soldurile si miscarile prin fin.usp_Balance_Get, fin.usp_AccountLedger_Get, fin.usp_GeneralLedger_Get (NET-06).</summary>
public sealed class BalanceStore(IDbSession session) : IBalanceStore
{
    public async Task<BalanceData> BalanceAsync(BalanceRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fin.usp_Balance_Get", new
        {
            request.CompanyId, request.ChartId, From = request.From, To = request.To, IncludeClosing = request.IncludeClosingEntries,
            request.AccountFilter, request.ByPartner, request.ByCostCenter, request.ByProject,
        }, ct)).ConfigureAwait(false);
        var year = await grid.ReadSingleAsync<(DateOnly Start, DateOnly End, bool IsAlternative)>().ConfigureAwait(false);
        var inputs = (await grid.ReadAsync<BalanceInput>().ConfigureAwait(false)).ToList();
        var accounts = (await grid.ReadAsync<BalanceAccount>().ConfigureAwait(false)).ToDictionary(a => a.Code, StringComparer.OrdinalIgnoreCase);
        return new BalanceData(year.Start, year.End, year.IsAlternative, inputs, accounts);
    }

    public async Task<(LedgerHeader Header, IReadOnlyList<LedgerLineRecord> Lines)> LedgerAsync(int companyId, LedgerFilter filter, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(filter);
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fin.usp_AccountLedger_Get", new
        {
            CompanyId = companyId, filter.AccountCode, From = filter.From, To = filter.To, filter.PartnerId, filter.CostCenterId, filter.ProjectId,
            filter.IncludeClosing, filter.Skip, filter.Take,
        }, ct)).ConfigureAwait(false);
        var header = await grid.ReadSingleAsync<LedgerHeader>().ConfigureAwait(false);
        var lines = (await grid.ReadAsync<LedgerLineRecord>().ConfigureAwait(false)).ToList();
        return (header, lines);
    }

    public async Task<IReadOnlyList<(string AccountCode, string CounterAccount, decimal Debit, decimal Credit)>> GeneralLedgerAsync(int companyId, DateOnly from,
        DateOnly to, CancellationToken ct) =>
        (await session.Connection.QueryAsync<(string, string, decimal, decimal)>(session.Proc("fin.usp_GeneralLedger_Get", new
        {
            CompanyId = companyId, From = from, To = to,
        }, ct)).ConfigureAwait(false)).ToList();

    public async Task<IReadOnlyList<CurrencyBalanceRecord>> CurrencyBalanceAsync(int companyId, DateOnly from, DateOnly to, string? accountFilter,
        CancellationToken ct) =>
        (await session.Connection.QueryAsync<CurrencyBalanceRecord>(session.Proc("fin.usp_Balance_Currency", new
        {
            CompanyId = companyId, From = from, To = to, AccountFilter = accountFilter,
        }, ct)).ConfigureAwait(false)).ToList();
}
