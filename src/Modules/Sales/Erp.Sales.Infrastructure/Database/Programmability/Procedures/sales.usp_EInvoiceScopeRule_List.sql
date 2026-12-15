CREATE OR ALTER PROCEDURE sales.usp_EInvoiceScopeRule_List
    @CompanyId int
AS
BEGIN
    -- Regulile e-Factura vazute de firma (02.03 V5 3.7): cele livrate si ale ei, pe domeniu si data.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT Id, Code, Name, PartnerScope, Mode, ValidFrom, ValidTo, LegalBasis, IsActive, IsSystem, RowVersion
    FROM sales.EInvoiceScopeRule
    WHERE CompanyId IS NULL OR CompanyId = @CompanyId
    ORDER BY PartnerScope, ValidFrom DESC, IsSystem, Code;
END;
