CREATE OR ALTER PROCEDURE purch.usp_PurchaseSettings_Get
    @CompanyId int
AS
BEGIN
    -- Setarile de achizitii ale firmei (02.04, A1 3.7). Firma fara rand primeste valorile implicite ale tabelului, cu RowVersion zero;
    -- randul se creeaza la activarea modulului (purch.usp_PurchaseSettings_Ensure) sau la prima salvare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT AllowInvoiceWithReceipt, ReceiptTolerancePct, UnderDeliveryAutoClosePct, RequiresOrder, RequiresOrderAboveAmount, BlindReceipt,
           ReceiptDateRule, PriceVarianceTolerancePct, PriceVarianceToleranceAmount, QtyVarianceTolerancePct, EInvoiceAutoMatch,
           EInvoiceAutoLearn, EInvoiceAutoDraft, DefaultReceiptWarehouseId, OrderPdfTemplateId, s.RowVersion,
           OrderConfirmationRequired, OrderConfirmationReminderDays, OverdueReminderDays, OrderReapprovalTolerancePct, OrderSendMode, ReceiveServicesOnReceipt,
           InvoiceApprovalWithoutOrderAboveRon, PaymentBlockOnDifferences, DomesticEInvoiceRequired, VatRoundingToleranceRon, GoodsInTransitReclass, InboxAssignment,
           RegistrationDeadlineDays, ImportCostRate, IntraEuCostRate, WaitForCostsOnImportReceipt, ViesCheckOnInvoice, DefaultCustomsBrokerId,
           LandedCostAutoValidateBelowRon, NeedReviewDays, RfqRequiredAboveRon, MinQuotesAboveRon, MinQuotesCount, RfqResponseDays, QuoteComparisonBasis,
           QuoteWeightPrice, QuoteWeightLeadTime, QuoteWeightPaymentTerm, QuoteWeightRating, ApprovalReminderHours,
           s.FreightItemVariantId, CAST(v.Code + N' · ' + v.Name AS nvarchar(400)) AS FreightItemLabel
    FROM purch.PurchaseSettings AS s
    LEFT JOIN core.ItemVariant AS v ON v.Id = s.FreightItemVariantId
    WHERE s.CompanyId = @CompanyId
    UNION ALL
    SELECT CAST(1 AS bit), CAST(0 AS decimal(9,4)), CAST(0 AS decimal(9,4)), CAST(1 AS tinyint), CAST(NULL AS decimal(19,4)), CAST(0 AS bit),
           CAST(1 AS tinyint), CAST(0.5 AS decimal(9,4)), CAST(10 AS decimal(19,4)), CAST(0 AS decimal(9,4)), CAST(1 AS bit),
           CAST(1 AS bit), CAST(0 AS bit), CAST(NULL AS int), CAST(NULL AS int), CAST(0 AS binary(8)),
           CAST(0 AS bit), CAST(2 AS tinyint), CAST(1 AS tinyint), CAST(0 AS decimal(9,4)), CAST(1 AS tinyint), CAST(0 AS bit),
           CAST(5000 AS decimal(19,4)), CAST(1 AS bit), CAST(1 AS tinyint), CAST(1 AS decimal(19,4)), CAST(1 AS bit), CAST(1 AS tinyint), CAST(5 AS tinyint),
           CAST(1 AS tinyint), CAST(1 AS tinyint), CAST(0 AS bit), CAST(1 AS bit), CAST(NULL AS int), CAST(500 AS decimal(19,4)),
           CAST(7 AS smallint), CAST(20000 AS decimal(19,4)), CAST(20000 AS decimal(19,4)), CAST(3 AS tinyint), CAST(5 AS tinyint), CAST(1 AS tinyint),
           CAST(70 AS tinyint), CAST(15 AS tinyint), CAST(10 AS tinyint), CAST(5 AS tinyint), CAST(24 AS smallint),
           CAST(NULL AS int), CAST(NULL AS nvarchar(400))
    WHERE NOT EXISTS (SELECT 1 FROM purch.PurchaseSettings WHERE CompanyId = @CompanyId);
END;
