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
        var purchases = (await grid.ReadAsync<PurchaseRow>().ConfigureAwait(false)).Select(r => new RegisteredPurchaseKey(r.PartnerFiscalCode, r.DocumentNumber)).ToList();
        var sales = (await grid.ReadAsync<SalesRow>().ConfigureAwait(false))
            .Select(r => new RegisteredSalesInvoice(r.SourceDocumentId, r.DocumentNumber, r.DocumentDate, r.PartnerFiscalCode, r.PartnerName,
                r.BaseRon, r.VatRon)).ToList();
        return (purchases, sales);
    }

    private sealed record PurchaseRow(string? PartnerFiscalCode, string DocumentNumber);

    private sealed record SalesRow(long SourceDocumentId, string DocumentNumber, DateOnly DocumentDate, string? PartnerFiscalCode, string? PartnerName,
        decimal BaseRon, decimal VatRon);
}
