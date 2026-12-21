using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Finance.Application.Accounting;

namespace Erp.Finance.Infrastructure.Accounting;

/// <summary>Conturile pe grupe de articole si pe gestiuni prin fin.usp_ItemGroupAccount_*, fin.usp_WarehouseAccount_* (NET-06).</summary>
public sealed class GroupAccountStore(IDbSession session) : IGroupAccountStore
{
    public async Task<IReadOnlyList<ItemGroupAccountDto>> ItemGroupAccountsAsync(int companyId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<ItemGroupAccountDto>(session.Proc("fin.usp_ItemGroupAccount_List", new { CompanyId = companyId }, ct)).ConfigureAwait(false)).ToList();

    public Task SaveItemGroupAccountAsync(int companyId, SaveItemGroupAccount input, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("fin.usp_ItemGroupAccount_Save", new
        {
            CompanyId = companyId, input.ItemGroupId, AccountKey = new DbString { Value = input.AccountKey, Length = 40, IsAnsi = true },
            AccountCode = input.AccountCode?.Trim(), UserId = userId,
        }, ct));

    public async Task<IReadOnlyList<WarehouseAccountDto>> WarehouseAccountsAsync(int companyId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<WarehouseAccountDto>(session.Proc("fin.usp_WarehouseAccount_List", new { CompanyId = companyId }, ct)).ConfigureAwait(false)).ToList();

    public Task SaveWarehouseAccountAsync(int companyId, SaveWarehouseAccount input, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("fin.usp_WarehouseAccount_Save", new
        {
            CompanyId = companyId, input.WarehouseId, AccountCode = input.AccountCode?.Trim(), input.IsOverride, UserId = userId,
        }, ct));
}
