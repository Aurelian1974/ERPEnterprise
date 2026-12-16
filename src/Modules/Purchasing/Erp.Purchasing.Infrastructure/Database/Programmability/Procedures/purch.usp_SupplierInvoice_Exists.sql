CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_Exists
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Factura de furnizor exista in firma (ISupplierInvoiceCheck, portul Stocurilor pentru documentul de costuri adaugate, S3 3.3).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM purch.SupplierInvoice WHERE Id = @Id AND CompanyId = @CompanyId) THEN 1 ELSE 0 END AS bit);
END;
