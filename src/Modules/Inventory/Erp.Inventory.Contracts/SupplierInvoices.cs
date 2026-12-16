namespace Erp.Inventory.Contracts;

/// <summary>
/// Factura de furnizor aleasa pe documentul de costuri adaugate (S3 3.3), implementat de Achizitii: coloana inv.LandedCost.SupplierInvoiceId n-are cheie straina
/// (alta schema, P1), deci factura se verifica prin port. Fara modul (nicio implementare) documentul nu poate avea factura.
/// </summary>
public interface ISupplierInvoiceCheck
{
    /// <summary>Factura exista in firma data.</summary>
    Task<bool> ExistsAsync(int companyId, long supplierInvoiceId, CancellationToken ct);
}
