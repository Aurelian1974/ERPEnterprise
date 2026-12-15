CREATE OR ALTER PROCEDURE sales.usp_Return_Settings
    @CompanyId int
AS
BEGIN
    -- Setarile V6 ale firmei (02.03, V6 3.10): verificarea de calitate la retur, nota de credit propusa automat la returul verificat, seria notelor de
    -- credit (goala = seria facturilor) si tipul documentului in e-Factura.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT s.ReturnQualityCheck, s.AutoCreditOnReturn, s.CreditNoteSeriesId, s.EInvoiceCreditNoteFormat
    FROM sales.SalesSettings AS s WHERE s.CompanyId = @CompanyId;
END;
