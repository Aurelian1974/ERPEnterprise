using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Suppliers;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Suppliers;

/// <summary>Conditiile comerciale ale furnizorilor prin purch.usp_SupplierTerms_* (A1 3.4).</summary>
public sealed class SupplierTermsStore(IDbSession session) : ISupplierTermsStore
{
    public async Task<SupplierTermsDetail> GetAsync(int companyId, int partnerId, CancellationToken ct) =>
        await session.Connection.QuerySingleAsync<SupplierTermsDetail>(session.Proc("purch.usp_SupplierTerms_Get",
            new { CompanyId = companyId, PartnerId = partnerId }, ct)).ConfigureAwait(false);

    public async Task<IReadOnlyList<SupplierTermsDetail>> ListAsync(int companyId, bool onlyBlocked, CancellationToken ct) =>
        (await session.Connection.QueryAsync<SupplierTermsDetail>(session.Proc("purch.usp_SupplierTerms_List",
            new { CompanyId = companyId, OnlyBlocked = onlyBlocked }, ct)).ConfigureAwait(false)).ToList();

    public Task<PurchasingSaved> SaveAsync(int companyId, SaveSupplierTerms t, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<PurchasingSaved>(session.Proc("purch.usp_SupplierTerms_Save", new
        {
            CompanyId = companyId, t.PartnerId, t.CurrencyCode, t.PaymentTermDays, t.PaymentMethodId, t.LeadTimeDays, t.MinOrderAmount,
            t.Incoterm, t.IncotermPlace, t.TransportModeCode, t.TransactionNatureCode, t.DefaultWarehouseId, t.BuyerUserId,
            t.DefaultOrderTransactionTypeId, t.DefaultReceiptTransactionTypeId, t.DefaultInvoiceTransactionTypeId, t.OrderChannel,
            t.OrderEmail, RequiresOrder = (byte?)t.RequiresOrder, t.ReceiptTolerancePct, t.ReceiptMinShelfLifePct, t.IsBlocked, t.BlockReason,
            t.IsCritical, t.Rating, t.Notes, t.RowVersion, ActorId = userId, t.ConfirmationRequired, t.AutoEmailSupplier, t.DefaultItemVariantId,
        }, ct));
}
