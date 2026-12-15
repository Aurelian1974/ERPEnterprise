CREATE OR ALTER PROCEDURE sales.usp_CustomerSales_Summary
    @CompanyId int,
    @PartnerId int,
    @From      date,
    @To        date
AS
BEGIN
    -- Istoricul de vanzari al unui client pe o perioada (02.03, V7 6, ICustomerSalesQueries): vanzarea neta, cantitatea, facturile si ultima factura.
    -- Pe partenerul efectiv (N5.7): istoricul cuprinde si partenerii uniti in el (core.fn_PartnerMembers).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT ISNULL(SUM(f.NetAmountRon), 0) AS NetAmountRon, ISNULL(SUM(f.QtyBase), 0) AS QtyBase,
           COUNT(DISTINCT CASE WHEN f.IsReversal = 0 AND f.AdjustmentOfLineId IS NULL THEN f.InvoiceId END) AS Invoices,
           MAX(CASE WHEN f.IsReversal = 0 THEN f.DocDate END) AS LastInvoiceDate
    FROM sales.SalesFactLine AS f
    WHERE f.CompanyId = @CompanyId AND f.PartnerId IN (SELECT m.PartnerId FROM core.fn_PartnerMembers(@PartnerId) AS m) AND f.DocDate BETWEEN @From AND @To;
END;
GO
