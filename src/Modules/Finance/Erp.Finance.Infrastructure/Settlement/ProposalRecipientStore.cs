using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application.Planning;

namespace Erp.Finance.Infrastructure.Settlement;

/// <summary>Destinatarii notificarilor de aprobare a propunerilor de plata, prin fin.usp_PaymentProposal_Recipients si _AwaitingSince.</summary>
public sealed class ProposalRecipientStore(IDbSession session) : IProposalRecipientStore
{
    public async Task<ProposalRecipients?> GetAsync(int companyId, int proposalId, CancellationToken ct)
    {
        var rows = (await session.Connection.QueryAsync<Row>(new CommandDefinition("fin.usp_PaymentProposal_Recipients", new { CompanyId = companyId, Id = proposalId },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false)).ToList();
        if (rows.Count == 0)
        {
            return null;
        }

        return new ProposalRecipients(rows[0].Number, rows[0].Level, rows[0].SubmissionNo, rows[0].WaitingSince,
            [.. rows.Where(r => r.UserId is not null && !r.IsSubstitute).Select(r => r.UserId!.Value)],
            [.. rows.Where(r => r.UserId is not null && r.IsSubstitute).Select(r => r.UserId!.Value)]);
    }

    public async Task<IReadOnlyList<int>> AwaitingSinceAsync(int companyId, DateTime cutoffUtc, CancellationToken ct) =>
        (await session.Connection.QueryAsync<int>(new CommandDefinition("fin.usp_PaymentProposal_AwaitingSince", new { CompanyId = companyId, CutoffUtc = cutoffUtc },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false)).ToList();

    private sealed record Row(string Number, byte Level, int SubmissionNo, DateTime WaitingSince, int? UserId, bool IsSubstitute);
}
