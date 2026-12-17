using System.Data;
using Dapper;
using Erp.Core.Contracts;

namespace Erp.Core.Infrastructure.Partners;

/// <summary>Limitele vechi din core.PartnerCredit, doar de citit (core.usp_PartnerCredit_ListFormer).</summary>
public sealed class FormerCreditLimits(IDbSession session) : IFormerCreditLimits
{
    public async Task<IReadOnlyList<FormerCreditLimit>> ListAsync(int companyId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<FormerCreditLimit>(new CommandDefinition("core.usp_PartnerCredit_ListFormer", new { CompanyId = companyId },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false)];
}
