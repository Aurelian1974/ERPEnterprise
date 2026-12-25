using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Settings;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Settings;

/// <summary>Setarile de achizitii ale firmei prin purch.usp_PurchaseSettings_* (A1 3.7).</summary>
public sealed class PurchaseSettingsStore(IDbSession session) : IPurchaseSettingsStore
{
    public Task<PurchaseSettingsDto> GetAsync(int companyId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<PurchaseSettingsDto>(session.Proc("purch.usp_PurchaseSettings_Get", new { CompanyId = companyId }, ct));

    public Task EnsureAsync(int companyId, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("purch.usp_PurchaseSettings_Ensure",
            new { CompanyId = companyId, UserId = userId == 0 ? 1 : userId }, ct));

    public Task<PurchasingSaved> SaveAsync(int companyId, SavePurchaseSettings s, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<PurchasingSaved>(session.Proc("purch.usp_PurchaseSettings_Save", new
        {
            CompanyId = companyId, s.AllowInvoiceWithReceipt, s.ReceiptTolerancePct, s.UnderDeliveryAutoClosePct, RequiresOrder = (byte)s.RequiresOrder,
            s.RequiresOrderAboveAmount, s.BlindReceipt, s.ReceiptDateRule, s.PriceVarianceTolerancePct, s.PriceVarianceToleranceAmount,
            s.QtyVarianceTolerancePct, s.EInvoiceAutoMatch, s.EInvoiceAutoLearn, s.EInvoiceAutoDraft, s.DefaultReceiptWarehouseId, s.OrderPdfTemplateId,
            s.RowVersion, UserId = userId, s.OrderConfirmationRequired, s.OrderConfirmationReminderDays, s.OverdueReminderDays, s.OrderReapprovalTolerancePct,
            s.OrderSendMode, s.ReceiveServicesOnReceipt, s.InvoiceApprovalWithoutOrderAboveRon, s.PaymentBlockOnDifferences, s.DomesticEInvoiceRequired,
            s.VatRoundingToleranceRon, s.GoodsInTransitReclass, s.InboxAssignment, s.RegistrationDeadlineDays, s.ImportCostRate, s.IntraEuCostRate,
            s.WaitForCostsOnImportReceipt, s.ViesCheckOnInvoice, s.DefaultCustomsBrokerId, s.LandedCostAutoValidateBelowRon,
            s.NeedReviewDays, s.RfqRequiredAboveRon, s.MinQuotesAboveRon, s.MinQuotesCount, s.RfqResponseDays, s.QuoteComparisonBasis, s.QuoteWeightPrice,
            s.QuoteWeightLeadTime, s.QuoteWeightPaymentTerm, s.QuoteWeightRating, s.ApprovalReminderHours, s.FreightItemVariantId,
        }, ct));
}

/// <summary>Setarile firmei pentru celelalte parti si module (A1 6): citire fara scriere, cu valorile implicite pentru firma neactivata.</summary>
public sealed class PurchaseSettingsProvider(IPurchaseSettingsStore store) : IPurchaseSettingsProvider
{
    public Task<PurchaseSettingsDto> GetAsync(int companyId, CancellationToken ct) => store.GetAsync(companyId, ct);
}
