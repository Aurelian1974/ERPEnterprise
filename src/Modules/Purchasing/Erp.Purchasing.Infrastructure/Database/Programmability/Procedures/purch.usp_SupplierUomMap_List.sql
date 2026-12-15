CREATE OR ALTER PROCEDURE purch.usp_SupplierUomMap_List
    @PartnerId int
AS
BEGIN
    -- Maparile UM-ului furnizorului (02.04, A1 3.5): cele pe varianta dupa cele generale.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT m.Id, m.PartnerId, m.SupplierUomCode, m.ItemVariantId, v.Code AS VariantCode, m.UomId, u.Code AS UomCode, m.RowVersion
    FROM purch.SupplierUomMap AS m
    JOIN core.UnitOfMeasure AS u ON u.Id = m.UomId
    LEFT JOIN core.ItemVariant AS v ON v.Id = m.ItemVariantId
    WHERE m.PartnerId = @PartnerId
    ORDER BY m.SupplierUomCode, CASE WHEN m.ItemVariantId IS NULL THEN 0 ELSE 1 END, v.Code;
END;
