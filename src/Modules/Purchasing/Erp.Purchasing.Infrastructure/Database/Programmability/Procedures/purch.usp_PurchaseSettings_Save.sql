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
    @ReceiveServicesOnReceipt      bit = 0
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
        THROW 53008, N'Setările de achiziții nu sunt valide: toleranțele sunt între 0 și 100, pragurile nu sunt negative.', 1;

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
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE CompanyId = @CompanyId AND RowVersion = @RowVersion;

    IF @@ROWCOUNT = 0
        THROW 53014, N'Setările de achiziții au fost modificate de alt utilizator; reîncărcați datele.', 1;

    SELECT Id, RowVersion FROM purch.PurchaseSettings WHERE CompanyId = @CompanyId;
END;
