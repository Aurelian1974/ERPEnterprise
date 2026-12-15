CREATE OR ALTER PROCEDURE purch.usp_SupplierItemMatchRule_List
    @CompanyId int,
    @PartnerId int
AS
BEGIN
    -- Regulile de potrivire pe denumire ale furnizorului in firma (02.04, A1 3.5), in ordinea prioritatii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id, r.PartnerId, r.Pattern, r.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, r.Priority, r.CostCenterId, r.ProjectId,
           r.IsActive, r.RowVersion
    FROM purch.SupplierItemMatchRule AS r
    JOIN core.ItemVariant AS v ON v.Id = r.ItemVariantId
    WHERE r.CompanyId = @CompanyId AND r.PartnerId = @PartnerId
    ORDER BY r.Priority, r.Id;
END;
