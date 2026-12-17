using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Invoices;

/// <summary>
/// Factura există în firmă (purch.usp_SupplierInvoice_Exists): portul Stocurilor, pentru documentul de costuri adăugate, și contractul citit de Finanțe, pentru
/// linia decontului de cheltuieli.
/// </summary>
public sealed class SupplierInvoiceCheck(IDbSession session) : ISupplierInvoiceCheck, ISupplierInvoiceDirectory
{
    public Task<bool> ExistsAsync(int companyId, long supplierInvoiceId, CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<bool>(new CommandDefinition("purch.usp_SupplierInvoice_Exists", new { CompanyId = companyId, Id = supplierInvoiceId },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));
}
