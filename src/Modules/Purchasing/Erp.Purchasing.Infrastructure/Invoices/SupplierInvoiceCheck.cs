using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Inventory.Contracts;

namespace Erp.Purchasing.Infrastructure.Invoices;

/// <summary>Portul Stocurilor: factura documentului de costuri adăugate e a firmei (purch.usp_SupplierInvoice_Exists).</summary>
public sealed class SupplierInvoiceCheck(IDbSession session) : ISupplierInvoiceCheck
{
    public Task<bool> ExistsAsync(int companyId, long supplierInvoiceId, CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<bool>(new CommandDefinition("purch.usp_SupplierInvoice_Exists", new { CompanyId = companyId, Id = supplierInvoiceId },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));
}
