using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Purchasing.Application.Orders;

namespace Erp.Purchasing.Infrastructure.Orders;

/// <summary>Destinatarii notificarii de aprobare prin purch.usp_PurchaseApproval_Recipients.</summary>
public sealed class ApprovalRecipientStore(IDbSession session) : IApprovalRecipientStore
{
    public async Task<ApprovalRecipients?> GetAsync(int companyId, string documentType, long documentId, CancellationToken ct)
    {
        var rows = (await session.Connection.QueryAsync<Row>(session.Proc("purch.usp_PurchaseApproval_Recipients",
            new { CompanyId = companyId, DocumentType = documentType, DocumentId = documentId }, ct)).ConfigureAwait(false)).ToList();
        if (rows.Count == 0)
        {
            return null;
        }

        return new ApprovalRecipients(rows[0].Number, rows[0].Level, rows[0].SubmittedAt,
            [.. rows.Where(r => !r.IsSubstitute).Select(r => r.UserId)], [.. rows.Where(r => r.IsSubstitute).Select(r => r.UserId)]);
    }

    public async Task<IReadOnlyList<WaitingApproval>> WaitingAsync(int companyId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<WaitingApproval>(session.Proc("purch.usp_PurchaseApproval_Waiting", new { CompanyId = companyId }, ct)).ConfigureAwait(false)).ToList();

    private sealed record Row(string? Number, byte Level, DateTime SubmittedAt, int UserId, bool IsSubstitute);
}
