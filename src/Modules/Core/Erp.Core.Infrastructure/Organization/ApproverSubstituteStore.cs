using System.Data;
using Dapper;
using Erp.Core.Application.Organization;
using Erp.Core.Contracts;

namespace Erp.Core.Infrastructure.Organization;

/// <summary>Inlocuitorii aprobatorilor prin procedurile core.usp_ApproverSubstitute_* (NET-06), in tranzactia cererii.</summary>
public sealed class ApproverSubstituteStore(IDbSession session) : IApproverSubstituteStore
{
    public async Task<IReadOnlyList<ApproverSubstituteDto>> ListAsync(int companyId, int? userId, DateOnly today, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<Row>(Command("core.usp_ApproverSubstitute_List",
            new { CompanyId = companyId, UserId = userId, Today = today.ToDateTime(TimeOnly.MinValue) }, ct)).ConfigureAwait(false))
            .Select(r => new ApproverSubstituteDto(r.Id, r.UserId, r.UserName, r.SubstituteUserId, r.SubstituteName, DateOnly.FromDateTime(r.ValidFrom),
                DateOnly.FromDateTime(r.ValidTo), r.Reason, r.IsCurrent, Convert.ToBase64String(r.RowVersion)))];

    public Task<int> SaveAsync(int companyId, int actorId, SaveApproverSubstitute s, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(Command("core.usp_ApproverSubstitute_Save", new
        {
            CompanyId = companyId, ActorId = actorId, s.Id, s.UserId, s.SubstituteUserId, ValidFrom = s.ValidFrom.ToDateTime(TimeOnly.MinValue),
            ValidTo = s.ValidTo.ToDateTime(TimeOnly.MinValue), s.Reason, RowVersion = s.RowVersion is null ? null : Convert.FromBase64String(s.RowVersion),
        }, ct));

    public Task<int?> OwnerAsync(int companyId, int id, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<int?>(Command("core.usp_ApproverSubstitute_Owner", new { CompanyId = companyId, Id = id }, ct));

    public Task DeleteAsync(int companyId, int id, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("core.usp_ApproverSubstitute_Delete", new { CompanyId = companyId, Id = id }, ct));

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record Row(int Id, int UserId, string UserName, int SubstituteUserId, string SubstituteName, DateTime ValidFrom, DateTime ValidTo, string? Reason, bool IsCurrent,
        byte[] RowVersion);
}
