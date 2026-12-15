CREATE OR ALTER PROCEDURE inv.usp_InventoryCount_StatusReport
    @CompanyId int,
    @Year      int
AS
BEGIN
    -- Situatia inventarelor (02.05, S6 10): pe gestiunile active de tip depozit, magazin sau custodie, ultimul inventar finalizat (data,
    -- tipul, plusul, minusul) si cate inventare au fost finalizate in anul cerut; gestiunile fara inventar in an (Legea 82/1991, art. 7) se vad.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT w.Id AS WarehouseId, w.Code AS WarehouseCode, w.Name AS WarehouseName, w.Kind AS WarehouseKind, w.DimensionValueId AS WarehouseDimensionId,
        l.Id AS LastCountId, l.Number AS LastNumber, l.ReferenceAt AS LastReferenceAt, l.CountType AS LastCountType, ISNULL(l.PlusValue, 0) AS LastPlusValue,
        ISNULL(l.MinusValue, 0) AS LastMinusValue,
        (SELECT COUNT(*) FROM inv.InventoryCount AS c WHERE c.WarehouseId = w.Id AND c.Status = 5 AND YEAR(c.ReferenceAt) = @Year) AS CountsInYear,
        (SELECT COUNT(*) FROM inv.InventoryCount AS c WHERE c.WarehouseId = w.Id AND c.Status IN (1, 2, 3, 4)) AS OpenCounts
    FROM inv.Warehouse AS w
    OUTER APPLY (
        SELECT TOP (1) c.Id, c.Number, c.ReferenceAt, c.CountType,
            (SELECT SUM(d.DiffValue) FROM inv.InventoryDifference AS d WHERE d.InventoryCountId = c.Id AND d.DiffValue > 0 AND d.IsForeignSerial = 0) AS PlusValue,
            (SELECT -SUM(d.DiffValue) FROM inv.InventoryDifference AS d WHERE d.InventoryCountId = c.Id AND d.DiffValue < 0 AND d.IsForeignSerial = 0) AS MinusValue
        FROM inv.InventoryCount AS c
        WHERE c.WarehouseId = w.Id AND c.Status = 5 AND YEAR(c.ReferenceAt) <= @Year
        ORDER BY c.ReferenceAt DESC, c.Id DESC
    ) AS l
    WHERE w.CompanyId = @CompanyId AND w.IsActive = 1 AND w.Kind IN (1, 2, 4)
    ORDER BY CASE WHEN EXISTS (SELECT 1 FROM inv.InventoryCount AS c WHERE c.WarehouseId = w.Id AND c.Status = 5 AND YEAR(c.ReferenceAt) = @Year) THEN 1 ELSE 0 END,
        w.Code;
END;
