CREATE OR ALTER PROCEDURE purch.usp_PurchaseSettings_Save
    @CompanyId                    int,
    @AllowInvoiceWithReceipt      bit,
    @ReceiptTolerancePct          decimal(9,4),
    @UnderDeliveryAutoClosePct    decimal(9,4),
    @RequiresOrder                tinyint,
    @RequiresOrderAboveAmount     decimal(19,4) = NULL,
    @BlindReceipt                 bit,
    @ReceiptDateRule              tinyint,
    @PriceVarianceTolerancePct    decimal(9,4),
    @PriceVarianceToleranceAmount decimal(19,4),
    @QtyVarianceTolerancePct      decimal(9,4),
    @EInvoiceAutoMatch            bit,
    @EInvoiceAutoLearn            bit,
    @EInvoiceAutoDraft            bit,
    @DefaultReceiptWarehouseId    int = NULL,
    @OrderPdfTemplateId           int = NULL,
    @RowVersion                   binary(8),
    @UserId                       int,
    @OrderConfirmationRequired     bit = 0,
    @OrderConfirmationReminderDays tinyint = 2,
    @OverdueReminderDays           tinyint = 1,
    @OrderReapprovalTolerancePct   decimal(9,4) = 0,
    @OrderSendMode                 tinyint = 1,
    @ReceiveServicesOnReceipt      bit = 0,
    @InvoiceApprovalWithoutOrderAboveRon decimal(19,4) = 5000,
    @PaymentBlockOnDifferences     bit = 1,
    @DomesticEInvoiceRequired      tinyint = 1,
    @VatRoundingToleranceRon       decimal(19,4) = 1,
    @GoodsInTransitReclass         bit = 1,
    @InboxAssignment               tinyint = 1,
    @RegistrationDeadlineDays      tinyint = 5,
    @ImportCostRate                tinyint = 1,
    @IntraEuCostRate               tinyint = 1,
    @WaitForCostsOnImportReceipt   bit = 0,
    @ViesCheckOnInvoice            bit = 1,
    @DefaultCustomsBrokerId        int = NULL,
    @LandedCostAutoValidateBelowRon decimal(19,4) = 500,
    -- Setarile A2 (02.04, A2 3.6): NULL pastreaza valoarea curenta a firmei.
    @NeedReviewDays                smallint = NULL,
    @RfqRequiredAboveRon           decimal(19,4) = NULL,
    @MinQuotesAboveRon             decimal(19,4) = NULL,
    @MinQuotesCount                tinyint = NULL,
    @RfqResponseDays               tinyint = NULL,
    @QuoteComparisonBasis          tinyint = NULL,
    @QuoteWeightPrice              tinyint = NULL,
    @QuoteWeightLeadTime           tinyint = NULL,
    @QuoteWeightPaymentTerm        tinyint = NULL,
    @QuoteWeightRating             tinyint = NULL,
    @ApprovalReminderHours         smallint = NULL,
    -- Articolul de transport (A3 CF-OF): NULL pastreaza valoarea, 0 o sterge, altfel un serviciu activ (nestocabil).
    @FreightItemVariantId          int = NULL
AS
BEGIN
    -- Setarile de achizitii ale firmei (02.04, A1 3.7). Valori lipsa sau in afara intervalelor: 53008; versiune diferita: 53014.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @AllowInvoiceWithReceipt IS NULL OR @ReceiptTolerancePct IS NULL OR @UnderDeliveryAutoClosePct IS NULL OR @RequiresOrder IS NULL
       OR @BlindReceipt IS NULL OR @ReceiptDateRule IS NULL OR @PriceVarianceTolerancePct IS NULL OR @PriceVarianceToleranceAmount IS NULL
       OR @QtyVarianceTolerancePct IS NULL OR @EInvoiceAutoMatch IS NULL OR @EInvoiceAutoLearn IS NULL OR @EInvoiceAutoDraft IS NULL
       OR @OrderConfirmationRequired IS NULL OR @OrderConfirmationReminderDays IS NULL OR @OverdueReminderDays IS NULL
       OR @OrderReapprovalTolerancePct IS NULL OR @OrderSendMode IS NULL
       OR @ReceiptTolerancePct NOT BETWEEN 0 AND 100 OR @UnderDeliveryAutoClosePct NOT BETWEEN 0 AND 100
       OR @PriceVarianceTolerancePct NOT BETWEEN 0 AND 100 OR @QtyVarianceTolerancePct NOT BETWEEN 0 AND 100
       OR @PriceVarianceToleranceAmount < 0 OR @RequiresOrderAboveAmount < 0
       OR @RequiresOrder NOT IN (0, 1, 2) OR @ReceiptDateRule NOT IN (1, 2)
       OR @OrderReapprovalTolerancePct NOT BETWEEN 0 AND 100 OR @OrderSendMode NOT IN (1, 2)
       OR @InvoiceApprovalWithoutOrderAboveRon < 0 OR @DomesticEInvoiceRequired NOT IN (0, 1, 2) OR @VatRoundingToleranceRon < 0 OR @InboxAssignment NOT IN (1, 2, 3)
       OR ISNULL(@ImportCostRate, 1) NOT IN (1, 2) OR ISNULL(@IntraEuCostRate, 1) NOT IN (1, 2) OR @LandedCostAutoValidateBelowRon < 0
       OR @NeedReviewDays NOT BETWEEN 1 AND 365 OR @RfqRequiredAboveRon < 0 OR @MinQuotesAboveRon < 0 OR @MinQuotesCount NOT BETWEEN 1 AND 20
       OR @RfqResponseDays NOT BETWEEN 1 AND 60 OR @QuoteComparisonBasis NOT IN (1, 2) OR @ApprovalReminderHours NOT BETWEEN 1 AND 720
       -- Ponderile scorului vin toate sau niciuna si insumeaza 100 (CK_PurchaseSettings_QuoteWeights).
       OR (COALESCE(@QuoteWeightPrice, @QuoteWeightLeadTime, @QuoteWeightPaymentTerm, @QuoteWeightRating) IS NOT NULL
           AND (@QuoteWeightPrice IS NULL OR @QuoteWeightLeadTime IS NULL OR @QuoteWeightPaymentTerm IS NULL OR @QuoteWeightRating IS NULL
                OR @QuoteWeightPrice + @QuoteWeightLeadTime + @QuoteWeightPaymentTerm + @QuoteWeightRating <> 100))
        THROW 53008, N'Setările de achiziții nu sunt valide: toleranțele sunt între 0 și 100, pragurile nu sunt negative.', 1;

    IF @FreightItemVariantId > 0 AND NOT EXISTS (SELECT 1 FROM core.ItemVariant AS v JOIN core.Item AS i ON i.Id = v.ItemId
                                                 WHERE v.Id = @FreightItemVariantId AND v.IsActive = 1 AND i.IsActive = 1 AND i.IsStockable = 0)
        THROW 53008, N'Articolul de transport trebuie să fie un serviciu activ (nestocabil).', 1;

    UPDATE purch.PurchaseSettings
    SET AllowInvoiceWithReceipt = @AllowInvoiceWithReceipt, ReceiptTolerancePct = @ReceiptTolerancePct,
        UnderDeliveryAutoClosePct = @UnderDeliveryAutoClosePct, RequiresOrder = @RequiresOrder,
        RequiresOrderAboveAmount = @RequiresOrderAboveAmount, BlindReceipt = @BlindReceipt, ReceiptDateRule = @ReceiptDateRule,
        PriceVarianceTolerancePct = @PriceVarianceTolerancePct, PriceVarianceToleranceAmount = @PriceVarianceToleranceAmount,
        QtyVarianceTolerancePct = @QtyVarianceTolerancePct, EInvoiceAutoMatch = @EInvoiceAutoMatch,
        EInvoiceAutoLearn = @EInvoiceAutoLearn, EInvoiceAutoDraft = @EInvoiceAutoDraft,
        DefaultReceiptWarehouseId = @DefaultReceiptWarehouseId, OrderPdfTemplateId = @OrderPdfTemplateId,
        OrderConfirmationRequired = @OrderConfirmationRequired, OrderConfirmationReminderDays = @OrderConfirmationReminderDays,
        OverdueReminderDays = @OverdueReminderDays, OrderReapprovalTolerancePct = @OrderReapprovalTolerancePct, OrderSendMode = @OrderSendMode,
        ReceiveServicesOnReceipt = ISNULL(@ReceiveServicesOnReceipt, 0),
        InvoiceApprovalWithoutOrderAboveRon = ISNULL(@InvoiceApprovalWithoutOrderAboveRon, 5000), PaymentBlockOnDifferences = ISNULL(@PaymentBlockOnDifferences, 1),
        DomesticEInvoiceRequired = ISNULL(@DomesticEInvoiceRequired, 1), VatRoundingToleranceRon = ISNULL(@VatRoundingToleranceRon, 1),
        GoodsInTransitReclass = ISNULL(@GoodsInTransitReclass, 1), InboxAssignment = ISNULL(@InboxAssignment, 1), RegistrationDeadlineDays = ISNULL(@RegistrationDeadlineDays, 5),
        ImportCostRate = ISNULL(@ImportCostRate, 1), IntraEuCostRate = ISNULL(@IntraEuCostRate, 1),
        WaitForCostsOnImportReceipt = ISNULL(@WaitForCostsOnImportReceipt, 0), ViesCheckOnInvoice = ISNULL(@ViesCheckOnInvoice, 1),
        DefaultCustomsBrokerId = @DefaultCustomsBrokerId, LandedCostAutoValidateBelowRon = ISNULL(@LandedCostAutoValidateBelowRon, 500),
        NeedReviewDays = ISNULL(@NeedReviewDays, NeedReviewDays), RfqRequiredAboveRon = ISNULL(@RfqRequiredAboveRon, RfqRequiredAboveRon),
        MinQuotesAboveRon = ISNULL(@MinQuotesAboveRon, MinQuotesAboveRon), MinQuotesCount = ISNULL(@MinQuotesCount, MinQuotesCount),
        RfqResponseDays = ISNULL(@RfqResponseDays, RfqResponseDays), QuoteComparisonBasis = ISNULL(@QuoteComparisonBasis, QuoteComparisonBasis),
        QuoteWeightPrice = ISNULL(@QuoteWeightPrice, QuoteWeightPrice), QuoteWeightLeadTime = ISNULL(@QuoteWeightLeadTime, QuoteWeightLeadTime),
        QuoteWeightPaymentTerm = ISNULL(@QuoteWeightPaymentTerm, QuoteWeightPaymentTerm), QuoteWeightRating = ISNULL(@QuoteWeightRating, QuoteWeightRating),
        ApprovalReminderHours = ISNULL(@ApprovalReminderHours, ApprovalReminderHours),
        FreightItemVariantId = CASE WHEN @FreightItemVariantId IS NULL THEN FreightItemVariantId WHEN @FreightItemVariantId = 0 THEN NULL ELSE @FreightItemVariantId END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE CompanyId = @CompanyId AND RowVersion = @RowVersion;

    IF @@ROWCOUNT = 0
        THROW 53014, N'Setările de achiziții au fost modificate de alt utilizator; reîncărcați datele.', 1;

    SELECT Id, RowVersion FROM purch.PurchaseSettings WHERE CompanyId = @CompanyId;
END;
