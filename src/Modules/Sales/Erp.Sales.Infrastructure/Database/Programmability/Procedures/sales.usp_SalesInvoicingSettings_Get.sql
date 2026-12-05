CREATE OR ALTER PROCEDURE sales.usp_SalesInvoicingSettings_Get
    @CompanyId int
AS
BEGIN
    -- Setarile facturarii ale firmei (02.03, V5 3.10), din randul setarilor de vanzari.
    SET NOCOUNT ON;
    SELECT MassInvoicingMode, CONVERT(varchar(5), MassInvoicingTime, 108) AS MassInvoicingTime, MassInvoicingAutoValidate, EmailOnValidation, EInvoiceSendMode,
           EInvoiceSendTimes, EInvoiceForeignPartners, EInvoiceAttachPdf, EInvoiceSendDeadlineDays, UninvoicedVatAtMonthEnd, PublicAuthorityMaxTermDays,
           CashPaymentLimitCheck, CashPaymentLimitAmount, RowVersion
    FROM sales.SalesSettings WHERE CompanyId = @CompanyId;
END;
