using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Finance.Application.Accounts;

namespace Erp.Finance.Infrastructure.Accounts;

/// <summary>Datele asistentului „Imparte contul” prin fin.usp_Account_SplitInfo (NET-06).</summary>
public sealed class AccountSplitStore(IDbSession session) : IAccountSplitStore
{
    public async Task<SplitInfo> LoadAsync(int companyId, int accountId, DateOnly splitDate, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fin.usp_Account_SplitInfo",
            new { CompanyId = companyId, AccountId = accountId, SplitDate = splitDate }, ct)).ConfigureAwait(false);
        var account = (await grid.ReadAsync<SplitSourceAccount>().ConfigureAwait(false)).SingleOrDefault();
        var children = (await grid.ReadAsync<SplitChildAccount>().ConfigureAwait(false)).ToList();
        var balances = (await grid.ReadAsync<BalanceRow>().ConfigureAwait(false)).Select(b => new SplitBalanceRow(b.PartnerId, b.EmployeeId, b.CostCenterId,
            b.ProjectId, b.WarehouseId, b.SiteId, b.CurrencyCode?.Trim(), b.NetRon, b.NetCurrency)).ToList();
        return new SplitInfo(account, children, balances);
    }

    private sealed record BalanceRow(int? PartnerId, int? EmployeeId, int? CostCenterId, int? ProjectId, int? WarehouseId, int? SiteId, string? CurrencyCode,
        decimal NetRon, decimal NetCurrency);
}
