CREATE OR ALTER PROCEDURE inv.usp_InventoryCode_Resolve
    @CompanyId int,
    @Codes     inv.tt_Code READONLY
AS
BEGIN
    -- Rezolvarea codurilor scanate la numarare (02.05, S6 3.2, 6): codul de bare al variantei (core.fn_ItemBarcode_Resolve, cu UM lui;
    -- NUCLEU 7, D1) sau codul CKU al unui lot (inv.Lot, cu varianta si lotul). Codurile necunoscute nu se intorc.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT c.Code, b.ItemId, b.VariantId AS ItemVariantId, b.UomId, CAST(NULL AS int) AS LotId
    FROM @Codes AS c
    CROSS APPLY core.fn_ItemBarcode_Resolve(c.Code) AS b
    UNION ALL
    SELECT c.Code, iv.ItemId, l.ItemVariantId, CAST(NULL AS int), l.Id
    FROM @Codes AS c
    JOIN inv.Lot AS l ON l.CkuCode = c.Code AND l.CompanyId = @CompanyId
    JOIN core.ItemVariant AS iv ON iv.Id = l.ItemVariantId
    WHERE NOT EXISTS (SELECT 1 FROM core.fn_ItemBarcode_Resolve(c.Code));
END;
