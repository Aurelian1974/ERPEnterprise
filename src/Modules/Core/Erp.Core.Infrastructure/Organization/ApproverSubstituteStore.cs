using Dapper;
using Erp.Core.Application.Organization;
using Erp.Core.Contracts;
using Erp.Data;

namespace Erp.Core.Infrastructure.Organization;

/// <summary>Inlocuitorii aprobatorilor prin procedurile core.usp_ApproverSubstitute_* (NET-06), in tranzactia cererii.</summary>
public sealed class ApproverSubstituteStore(IDbSession session) : IApproverSubstituteStore
{
    public async Task<IReadOnlyList<ApproverSubstituteDto>> ListAsync(int companyId, int? userId, DateOnly today, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<ApproverSubstituteDto>(session.Proc("core.usp_ApproverSubstitute_List",
            new { CompanyId = companyId, UserId = userId, Today = today }, ct)).ConfigureAwait(false)];

    public Task<int> SaveAsync(int companyId, int actorId, SaveApproverSubstitute s, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(session.Proc("core.usp_ApproverSubstitute_Save", new
        {
            CompanyId = companyId, ActorId = actorId, s.Id, s.UserId, s.SubstituteUserId, ValidFrom = s.ValidFrom,
            ValidTo = s.ValidTo, s.Reason, s.RowVersion,
        }, ct));

    public Task<int?> OwnerAsync(int companyId, int id, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<int?>(session.Proc("core.usp_ApproverSubstitute_Owner", new { CompanyId = companyId, Id = id }, ct));

    public Task DeleteAsync(int companyId, int id, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("core.usp_ApproverSubstitute_Delete", new { CompanyId = companyId, Id = id }, ct));
}
