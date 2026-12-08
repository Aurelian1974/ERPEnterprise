using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Settings;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Settings;

/// <summary>Setarile de achizitii ale firmei prin purch.usp_PurchaseSettings_* (A1 3.7).</summary>
public sealed class PurchaseSettingsStore(IDbSession session) : IPurchaseSettingsStore
{
    public async Task<PurchaseSettingsDto> GetAsync(int companyId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<Row>(new CommandDefinition("purch.usp_PurchaseSettings_Get", new { CompanyId = companyId },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        return new PurchaseSettingsDto(r.AllowInvoiceWithReceipt, r.ReceiptTolerancePct, r.UnderDeliveryAutoClosePct, (RequiresOrderPolicy)r.RequiresOrder,
            r.RequiresOrderAboveAmount, r.BlindReceipt, r.ReceiptDateRule, r.PriceVarianceTolerancePct, r.PriceVarianceToleranceAmount,
            r.QtyVarianceTolerancePct, r.EInvoiceAutoMatch, r.EInvoiceAutoLearn, r.EInvoiceAutoDraft, r.DefaultReceiptWarehouseId, r.OrderPdfTemplateId,
            r.RowVersion, r.OrderConfirmationRequired, r.OrderConfirmationReminderDays, r.OverdueReminderDays, r.OrderReapprovalTolerancePct, r.OrderSendMode,
            r.ReceiveServicesOnReceipt, r.InvoiceApprovalWithoutOrderAboveRon, r.PaymentBlockOnDifferences, r.DomesticEInvoiceRequired, r.VatRoundingToleranceRon,
            r.GoodsInTransitReclass, r.InboxAssignment, r.RegistrationDeadlineDays, r.ImportCostRate, r.IntraEuCostRate, r.WaitForCostsOnImportReceipt,
            r.ViesCheckOnInvoice, r.DefaultCustomsBrokerId, r.LandedCostAutoValidateBelowRon, r.NeedReviewDays, r.RfqRequiredAboveRon, r.MinQuotesAboveRon,
            r.MinQuotesCount, r.RfqResponseDays, r.QuoteComparisonBasis, r.QuoteWeightPrice, r.QuoteWeightLeadTime, r.QuoteWeightPaymentTerm, r.QuoteWeightRating,
            r.ApprovalReminderHours, r.FreightItemVariantId, r.FreightItemLabel);
    }

    public Task EnsureAsync(int companyId, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(new CommandDefinition("purch.usp_PurchaseSettings_Ensure",
            new { CompanyId = companyId, UserId = userId == 0 ? 1 : userId }, session.Transaction, commandType: CommandType.StoredProcedure,
            cancellationToken: ct));

    public Task<PurchasingSaved> SaveAsync(int companyId, SavePurchaseSettings s, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<PurchasingSaved>(new CommandDefinition("purch.usp_PurchaseSettings_Save", new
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
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));

    private sealed record Row(bool AllowInvoiceWithReceipt, decimal ReceiptTolerancePct, decimal UnderDeliveryAutoClosePct, byte RequiresOrder,
        decimal? RequiresOrderAboveAmount, bool BlindReceipt, byte ReceiptDateRule, decimal PriceVarianceTolerancePct, decimal PriceVarianceToleranceAmount,
        decimal QtyVarianceTolerancePct, bool EInvoiceAutoMatch, bool EInvoiceAutoLearn, bool EInvoiceAutoDraft, int? DefaultReceiptWarehouseId,
        int? OrderPdfTemplateId, byte[] RowVersion, bool OrderConfirmationRequired, byte OrderConfirmationReminderDays, byte OverdueReminderDays,
        decimal OrderReapprovalTolerancePct, byte OrderSendMode, bool ReceiveServicesOnReceipt, decimal InvoiceApprovalWithoutOrderAboveRon,
        bool PaymentBlockOnDifferences, byte DomesticEInvoiceRequired, decimal VatRoundingToleranceRon, bool GoodsInTransitReclass, byte InboxAssignment,
        byte RegistrationDeadlineDays, byte ImportCostRate, byte IntraEuCostRate, bool WaitForCostsOnImportReceipt, bool ViesCheckOnInvoice,
        int? DefaultCustomsBrokerId, decimal LandedCostAutoValidateBelowRon, short NeedReviewDays, decimal RfqRequiredAboveRon, decimal MinQuotesAboveRon,
        byte MinQuotesCount, byte RfqResponseDays, byte QuoteComparisonBasis, byte QuoteWeightPrice, byte QuoteWeightLeadTime, byte QuoteWeightPaymentTerm,
        byte QuoteWeightRating, short ApprovalReminderHours, int? FreightItemVariantId, string? FreightItemLabel);
}

/// <summary>Setarile firmei pentru celelalte parti si module (A1 6): citire fara scriere, cu valorile implicite pentru firma neactivata.</summary>
public sealed class PurchaseSettingsProvider(IPurchaseSettingsStore store) : IPurchaseSettingsProvider
{
    public Task<PurchaseSettingsDto> GetAsync(int companyId, CancellationToken ct) => store.GetAsync(companyId, ct);
}
