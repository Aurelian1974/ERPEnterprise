using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;

namespace Erp.Sales.Infrastructure.Customers;

/// <summary>
/// Vizibilitatea soldurilor F3 pe portofoliul din Vanzari (F3 8, rolul „Agent de vanzari”; V1 3.7) prin sales.usp_VisibleCustomers_List: la scopul
/// „toti clientii” fara restrictie, altfel clientii agentului (si ai echipei lui).
/// </summary>
public sealed class SalesPartnerVisibility(IDbSession session) : IPartnerVisibility
{
    public async Task<IReadOnlyCollection<int>?> VisibleCustomersAsync(int companyId, int userId, DateOnly onDate, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(new CommandDefinition("sales.usp_VisibleCustomers_List",
            new { CompanyId = companyId, UserId = userId, OnDate = onDate.ToDateTime(TimeOnly.MinValue) }, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        var scope = await grid.ReadSingleAsync<byte>().ConfigureAwait(false);
        var partners = (await grid.ReadAsync<int>().ConfigureAwait(false)).ToHashSet();
        return scope == 1 ? null : partners;
    }
}
