CREATE OR ALTER PROCEDURE sales.usp_ReturnSettings_Get
    @CompanyId int
AS
BEGIN
    -- Setarile retururilor si ale notelor de credit ale firmei (02.03, V6 3.8), pentru ecranul de configurare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT s.ReturnQualityCheck, s.AutoCreditOnReturn, s.CreditNoteSeriesId, s.EInvoiceCreditNoteFormat, s.SgrReturnLookbackDays, s.RebateSettlementDay,
           s.RowVersion
    FROM sales.SalesSettings AS s WHERE s.CompanyId = @CompanyId;
END;
