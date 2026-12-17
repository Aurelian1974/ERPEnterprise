CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_Exists
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Factura de furnizor exista in firma: ISupplierInvoiceCheck (portul Stocurilor, documentul de costuri adaugate, S3 3.3) si
    -- ISupplierInvoiceDirectory (Finante, linia decontului de cheltuieli, F1 3.7).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM purch.SupplierInvoice WHERE Id = @Id AND CompanyId = @CompanyId) THEN 1 ELSE 0 END AS bit);
END;
