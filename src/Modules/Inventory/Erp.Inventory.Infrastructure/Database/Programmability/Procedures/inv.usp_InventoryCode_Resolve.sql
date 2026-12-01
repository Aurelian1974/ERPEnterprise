CREATE OR ALTER PROCEDURE inv.usp_InventoryCode_Resolve
    @CompanyId int,
    @Codes     inv.tt_Code READONLY
AS
BEGIN
    -- Rezolvarea codurilor scanate la numarare (02.05, S6 3.2, 6): codul de bare al articolului (core.ItemBarcode, cu UM lui; varianta doar
    -- daca articolul are una singura activa) sau codul CKU al unui lot (inv.Lot, cu varianta si lotul). Codurile necunoscute nu se intorc.
    SET NOCOUNT ON;

    SELECT c.Code, b.ItemId, v.ItemVariantId, b.UomId, CAST(NULL AS int) AS LotId
    FROM @Codes AS c
    JOIN core.ItemBarcode AS b ON b.Barcode = c.Code AND b.IsActive = 1
    OUTER APPLY (
        SELECT CASE WHEN COUNT(*) = 1 THEN MIN(iv.Id) END AS ItemVariantId
        FROM core.ItemVariant AS iv WHERE iv.ItemId = b.ItemId AND iv.IsActive = 1
    ) AS v
    UNION ALL
    SELECT c.Code, iv.ItemId, l.ItemVariantId, CAST(NULL AS int), l.Id
    FROM @Codes AS c
    JOIN inv.Lot AS l ON l.CkuCode = c.Code AND l.CompanyId = @CompanyId
    JOIN core.ItemVariant AS iv ON iv.Id = l.ItemVariantId
    WHERE NOT EXISTS (SELECT 1 FROM core.ItemBarcode AS b WHERE b.Barcode = c.Code AND b.IsActive = 1);
END;
