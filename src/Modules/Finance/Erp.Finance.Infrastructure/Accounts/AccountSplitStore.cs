using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application.Accounts;

namespace Erp.Finance.Infrastructure.Accounts;

/// <summary>Datele asistentului „Imparte contul” prin fin.usp_Account_SplitInfo (NET-06).</summary>
public sealed class AccountSplitStore(IDbSession session) : IAccountSplitStore
{
    public async Task<SplitInfo> LoadAsync(int companyId, int accountId, DateOnly splitDate, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(new CommandDefinition("fin.usp_Account_SplitInfo",
            new { CompanyId = companyId, AccountId = accountId, SplitDate = splitDate.ToDateTime(TimeOnly.MinValue) }, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        var account = (await grid.ReadAsync<AccountRow>().ConfigureAwait(false)).Select(a => new SplitSourceAccount(a.Id, a.Code, a.Level, a.IsActive,
            a.CompanyId, a.IsPostable)).SingleOrDefault();
        var children = (await grid.ReadAsync<ChildRow>().ConfigureAwait(false)).Select(c => new SplitChildAccount(c.Id, c.Code, c.IsActive, c.IsPostable,
            c.ValidFrom is { } f ? DateOnly.FromDateTime(f) : null, c.ValidTo is { } t ? DateOnly.FromDateTime(t) : null, c.CompanyId)).ToList();
        var balances = (await grid.ReadAsync<BalanceRow>().ConfigureAwait(false)).Select(b => new SplitBalanceRow(b.PartnerId, b.EmployeeId, b.CostCenterId,
            b.ProjectId, b.WarehouseId, b.SiteId, b.CurrencyCode?.Trim(), b.NetRon, b.NetCurrency)).ToList();
        return new SplitInfo(account, children, balances);
    }

    private sealed record AccountRow(int Id, string Code, byte Level, bool IsActive, int? CompanyId, bool IsPostable);

    private sealed record ChildRow(int Id, string Code, bool IsActive, bool IsPostable, DateTime? ValidFrom, DateTime? ValidTo, int? CompanyId);

    private sealed record BalanceRow(int? PartnerId, int? EmployeeId, int? CostCenterId, int? ProjectId, int? WarehouseId, int? SiteId, string? CurrencyCode,
        decimal NetRon, decimal NetCurrency);
}
