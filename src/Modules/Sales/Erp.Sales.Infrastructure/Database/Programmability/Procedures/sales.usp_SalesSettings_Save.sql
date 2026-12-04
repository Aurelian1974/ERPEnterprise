CREATE OR ALTER PROCEDURE sales.usp_SalesSettings_Save
    @CompanyId                    int,
    @AllowInvoiceWithDelivery     bit,
    @AllowAdvanceInvoices         bit,
    @DeliveryTolerancePct         decimal(9,4),
    @UnderDeliveryAutoClosePct    decimal(9,4),
    @ReserveOnConfirm             bit,
    @ReservationExpiryDays        smallint,
    @CreditCheckMode              tinyint,
    @CreditCheckPoints            tinyint,
    @CreditExposureIncludesOrders bit,
    @OverdueBlockDays             smallint,
    @CreditReleaseValidHours      smallint,
    @QuoteValidityDays            smallint,
    @RequiresCustomerOrderRef     bit,
    @DefaultInvoiceGrouping       tinyint,
    @UninvoicedDeliveryAlertDays  smallint,
    @MaxPaymentTermDays           smallint,
    @DefaultDeliveryWarehouseId   int = NULL,
    @DefaultPaymentMethodId       int = NULL,
    @EInvoiceSendDeadlineDays     tinyint,
    @EInvoiceDeadlineKind         tinyint,
    @EInvoiceCreditNoteFormat     smallint,
    @RowVersion                   binary(8),
    @PriceDateBasis               tinyint = 1,
    @UserId                       int
AS
BEGIN
    -- Setarile de vanzari ale firmei (02.03, V1 3.9). Valori lipsa sau in afara intervalelor: 52011; modalitatea de plata inactiva: 52018;
    -- versiune diferita: 52017. Gestiunea de livrare e verificata de aplicatie (gestiunile sunt ale Stocurilor).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @AllowInvoiceWithDelivery IS NULL OR @AllowAdvanceInvoices IS NULL OR @ReserveOnConfirm IS NULL OR @CreditExposureIncludesOrders IS NULL
       OR @RequiresCustomerOrderRef IS NULL
       OR ISNULL(@DeliveryTolerancePct, -1) NOT BETWEEN 0 AND 100 OR ISNULL(@UnderDeliveryAutoClosePct, -1) NOT BETWEEN 0 AND 100
       OR ISNULL(@ReservationExpiryDays, 0) <= 0 OR ISNULL(@CreditCheckMode, 9) NOT IN (0, 1, 2) OR ISNULL(@CreditCheckPoints, 9) NOT BETWEEN 0 AND 7
       OR (@CreditCheckMode = 2 AND @CreditCheckPoints = 0) OR ISNULL(@OverdueBlockDays, -1) < 0 OR ISNULL(@CreditReleaseValidHours, 0) <= 0
       OR ISNULL(@QuoteValidityDays, 0) <= 0 OR ISNULL(@DefaultInvoiceGrouping, 0) NOT BETWEEN 1 AND 5 OR ISNULL(@UninvoicedDeliveryAlertDays, -1) < 0
       OR ISNULL(@MaxPaymentTermDays, -1) < 0 OR ISNULL(@EInvoiceSendDeadlineDays, 0) = 0 OR ISNULL(@EInvoiceDeadlineKind, 0) NOT IN (1, 2)
       OR ISNULL(@EInvoiceCreditNoteFormat, 0) NOT IN (380, 381) OR ISNULL(@PriceDateBasis, 0) NOT IN (1, 2)
        THROW 52011, N'Setările de vânzări nu sunt valide: toleranțele sunt între 0 și 100, pragurile nu sunt negative, blocarea pentru credit cere un moment de verificare.', 1;

    IF @DefaultPaymentMethodId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.PaymentMethod WHERE Id = @DefaultPaymentMethodId AND IsActive = 1)
        THROW 52018, N'Modalitatea de plată implicită nu există sau este inactivă.', 1;

    UPDATE sales.SalesSettings
    SET AllowInvoiceWithDelivery = @AllowInvoiceWithDelivery, AllowAdvanceInvoices = @AllowAdvanceInvoices, DeliveryTolerancePct = @DeliveryTolerancePct,
        UnderDeliveryAutoClosePct = @UnderDeliveryAutoClosePct, ReserveOnConfirm = @ReserveOnConfirm, ReservationExpiryDays = @ReservationExpiryDays,
        CreditCheckMode = @CreditCheckMode, CreditCheckPoints = @CreditCheckPoints, CreditExposureIncludesOrders = @CreditExposureIncludesOrders,
        OverdueBlockDays = @OverdueBlockDays, CreditReleaseValidHours = @CreditReleaseValidHours, QuoteValidityDays = @QuoteValidityDays,
        RequiresCustomerOrderRef = @RequiresCustomerOrderRef, DefaultInvoiceGrouping = @DefaultInvoiceGrouping,
        UninvoicedDeliveryAlertDays = @UninvoicedDeliveryAlertDays, MaxPaymentTermDays = @MaxPaymentTermDays,
        DefaultDeliveryWarehouseId = @DefaultDeliveryWarehouseId, DefaultPaymentMethodId = @DefaultPaymentMethodId,
        EInvoiceSendDeadlineDays = @EInvoiceSendDeadlineDays, EInvoiceDeadlineKind = @EInvoiceDeadlineKind, EInvoiceCreditNoteFormat = @EInvoiceCreditNoteFormat,
        PriceDateBasis = @PriceDateBasis,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE CompanyId = @CompanyId AND RowVersion = @RowVersion;

    IF @@ROWCOUNT = 0
        THROW 52017, N'Setările de vânzări au fost modificate de alt utilizator; reîncărcați datele.', 1;

    SELECT Id, RowVersion FROM sales.SalesSettings WHERE CompanyId = @CompanyId;
END;
