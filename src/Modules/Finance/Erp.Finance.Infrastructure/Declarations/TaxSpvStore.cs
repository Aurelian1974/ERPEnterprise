using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Finance.Application.Declarations;

namespace Erp.Finance.Infrastructure.Declarations;

/// <summary>Facturile din registrul de TVA pentru potrivirea cu SPV (fin.usp_VatRegister_EInvoiceKeys; C4 3.4, 02.14 I5).</summary>
public sealed class TaxSpvStore(IDbSession session) : ITaxSpvStore
{
    public async Task<(IReadOnlyList<RegisteredPurchaseKey> Purchases, IReadOnlyList<RegisteredSalesInvoice> Sales)> ListAsync(int companyId, DateOnly from,
        DateOnly to, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fin.usp_VatRegister_EInvoiceKeys",
            new { CompanyId = companyId, From = from, To = to }, ct)).ConfigureAwait(false);
        var purchases = (await grid.ReadAsync<RegisteredPurchaseKey>().ConfigureAwait(false)).ToList();
        var sales = (await grid.ReadAsync<RegisteredSalesInvoice>().ConfigureAwait(false)).ToList();
        return (purchases, sales);
    }
}
