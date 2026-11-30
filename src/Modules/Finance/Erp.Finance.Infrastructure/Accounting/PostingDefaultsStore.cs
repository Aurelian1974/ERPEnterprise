using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application.Accounting;

namespace Erp.Finance.Infrastructure.Accounting;

/// <summary>Valorile implicite ale contarii prin fin.usp_PostingDefaults_Get (NET-06).</summary>
public sealed class PostingDefaultsStore(IDbSession session) : IPostingDefaultsStore
{
    public async Task<PostingDefaultsDto> GetAsync(int companyId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(new CommandDefinition("fin.usp_PostingDefaults_Get", new { CompanyId = companyId },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        var costCenterId = await grid.ReadSingleAsync<int?>().ConfigureAwait(false);
        var costCenters = (await grid.ReadAsync<PostingCostCenterOptionDto>().ConfigureAwait(false)).ToList();
        return new PostingDefaultsDto(costCenterId, costCenters);
    }
}
