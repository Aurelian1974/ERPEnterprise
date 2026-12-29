using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Purchasing.Application;

namespace Erp.Purchasing.Infrastructure;

/// <summary>Blocarea documentelor atinse de o comandă, prin purch.usp_PurchaseDocument_Lock (A5 4.11).</summary>
public sealed class PurchaseDocumentLock(IDbSession session) : IPurchaseDocumentLock
{
    public Task LockAsync(int companyId, string documentType, long documentId, CancellationToken ct, bool withOrders = false) =>
        session.Connection.ExecuteAsync(session.Proc("purch.usp_PurchaseDocument_Lock", new
        {
            CompanyId = companyId, DocumentType = documentType, DocumentId = documentId, WithOrders = withOrders,
        }, ct));
}
