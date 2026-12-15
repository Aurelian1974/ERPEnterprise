CREATE OR ALTER PROCEDURE sales.usp_SalesInvoicingSettings_Get
    @CompanyId int
AS
BEGIN
    -- Setarile facturarii ale firmei (02.03, V5 3.10), din randul setarilor de vanzari. Firma fara rand primeste valorile implicite ale tabelului, cu
    -- RowVersion zero, ca sales.usp_SalesSettings_Get (validarea facturii le citeste si inainte de prima salvare a ecranului).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT MassInvoicingMode, CONVERT(varchar(5), MassInvoicingTime, 108) AS MassInvoicingTime, MassInvoicingAutoValidate, EmailOnValidation, EInvoiceSendMode,
           EInvoiceSendTimes, EInvoiceForeignPartners, EInvoiceAttachPdf, EInvoiceSendDeadlineDays, UninvoicedVatAtMonthEnd, PublicAuthorityMaxTermDays,
           CashPaymentLimitCheck, CashPaymentLimitAmount, RowVersion
    FROM sales.SalesSettings WHERE CompanyId = @CompanyId
    UNION ALL
    SELECT CAST(0 AS tinyint), '20:00', CAST(1 AS bit), CAST(1 AS bit), CAST(1 AS tinyint), CAST(NULL AS nvarchar(50)), CAST(0 AS bit), CAST(0 AS bit),
           CAST(5 AS tinyint), CAST(1 AS tinyint), CAST(30 AS smallint), CAST(1 AS bit), CAST(5000 AS decimal(19,2)), CAST(0 AS binary(8))
    WHERE NOT EXISTS (SELECT 1 FROM sales.SalesSettings WHERE CompanyId = @CompanyId);
END;
