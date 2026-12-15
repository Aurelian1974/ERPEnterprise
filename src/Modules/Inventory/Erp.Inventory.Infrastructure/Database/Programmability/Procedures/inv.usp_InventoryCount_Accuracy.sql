CREATE OR ALTER PROCEDURE inv.usp_InventoryCount_Accuracy
    @CompanyId   int,
    @From        date,
    @To          date,
    @WarehouseId int = NULL
AS
BEGIN
    -- Precizia stocului (02.05, S6 10): pe gestiune si luna, din inventarele finalizate cu data de referinta in interval, procentul cheilor
    -- numarate fara diferenta si valoarea absoluta a diferentelor (seriile gasite in alta gestiune nu intra).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT w.Id AS WarehouseId, w.Code AS WarehouseCode, w.DimensionValueId AS WarehouseDimensionId,
        DATEFROMPARTS(YEAR(c.ReferenceAt), MONTH(c.ReferenceAt), 1) AS Month,
        COUNT(DISTINCT c.Id) AS Counts, COUNT(*) AS KeyLines, SUM(CASE WHEN d.DiffQty = 0 THEN 1 ELSE 0 END) AS ExactLines,
        CAST(ROUND(100.0 * SUM(CASE WHEN d.DiffQty = 0 THEN 1 ELSE 0 END) / COUNT(*), 2) AS decimal(5,2)) AS AccuracyPct,
        SUM(ABS(d.DiffValue)) AS AbsDiffValue, SUM(d.DiffValue) AS NetDiffValue
    FROM inv.InventoryCount AS c
    JOIN inv.Warehouse AS w ON w.Id = c.WarehouseId
    JOIN inv.InventoryDifference AS d ON d.InventoryCountId = c.Id AND d.IsForeignSerial = 0
    WHERE c.CompanyId = @CompanyId AND c.Status = 5 AND CAST(CAST(c.ReferenceAt AS datetime2(3)) AT TIME ZONE 'UTC' AT TIME ZONE N'E. Europe Standard Time' AS date) BETWEEN @From AND @To
      AND (@WarehouseId IS NULL OR c.WarehouseId = @WarehouseId)
    GROUP BY w.Id, w.Code, w.DimensionValueId, DATEFROMPARTS(YEAR(c.ReferenceAt), MONTH(c.ReferenceAt), 1)
    ORDER BY w.Code, Month;
END;
