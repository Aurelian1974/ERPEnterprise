CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoiceTrade_SetComputed
    @InvoiceId          bigint,
    @VatExigibilityDate date   = NULL,
    @ViesCheckId        bigint = NULL,
    @ReverseChargeReason nvarchar(500) = NULL,
    @ApprovedBy         int    = NULL
AS
BEGIN
    -- Exigibilitatea TVA si verificarea VIES ale facturii (02.04 A6 4.1 pasul 3); motivul taxarii inverse pastrate se scrie doar cand e dat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE purch.SupplierInvoiceTrade
    SET VatExigibilityDate = @VatExigibilityDate, ViesCheckId = @ViesCheckId,
        ReverseChargeReason = ISNULL(@ReverseChargeReason, ReverseChargeReason),
        ReverseChargeApprovedBy = CASE WHEN @ReverseChargeReason IS NULL THEN ReverseChargeApprovedBy ELSE @ApprovedBy END
    WHERE InvoiceId = @InvoiceId;
END;
