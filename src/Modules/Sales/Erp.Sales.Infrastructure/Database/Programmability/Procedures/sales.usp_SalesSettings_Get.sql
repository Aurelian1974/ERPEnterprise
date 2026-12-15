CREATE OR ALTER PROCEDURE sales.usp_SalesSettings_Get
    @CompanyId int
AS
BEGIN
    -- Setarile de vanzari ale firmei (02.03, V1 3.9). Firma fara rand primeste valorile implicite ale tabelului, cu RowVersion zero; randul se creeaza la
    -- activarea modulului (sales.usp_SalesSettings_Ensure) sau la prima deschidere a ecranului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT AllowInvoiceWithDelivery, AllowAdvanceInvoices, DeliveryTolerancePct, UnderDeliveryAutoClosePct, ReserveOnConfirm, ReservationExpiryDays,
           CreditCheckMode, CreditCheckPoints, CreditExposureIncludesOrders, OverdueBlockDays, CreditReleaseValidHours, QuoteValidityDays,
           RequiresCustomerOrderRef, DefaultInvoiceGrouping, UninvoicedDeliveryAlertDays, MaxPaymentTermDays, DefaultDeliveryWarehouseId,
           DefaultPaymentMethodId, EInvoiceSendDeadlineDays, EInvoiceDeadlineKind, EInvoiceCreditNoteFormat, RowVersion, PriceDateBasis
    FROM sales.SalesSettings
    WHERE CompanyId = @CompanyId
    UNION ALL
    SELECT CAST(1 AS bit), CAST(1 AS bit), CAST(0 AS decimal(9,4)), CAST(0 AS decimal(9,4)), CAST(1 AS bit), CAST(14 AS smallint),
           CAST(2 AS tinyint), CAST(5 AS tinyint), CAST(1 AS bit), CAST(30 AS smallint), CAST(48 AS smallint), CAST(30 AS smallint),
           CAST(0 AS bit), CAST(1 AS tinyint), CAST(5 AS smallint), CAST(60 AS smallint), CAST(NULL AS int),
           (SELECT Id FROM core.PaymentMethod WHERE CodeKey = N'OP' AND IsActive = 1), CAST(5 AS tinyint), CAST(1 AS tinyint), CAST(381 AS smallint),
           CAST(0 AS binary(8)), CAST(1 AS tinyint)
    WHERE NOT EXISTS (SELECT 1 FROM sales.SalesSettings WHERE CompanyId = @CompanyId);
END;
