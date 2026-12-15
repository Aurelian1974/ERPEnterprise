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

    -- Perioada e in zile ale Romaniei (NET-29): marginile ei, trecute in UTC, se compara cu referinta fara functii pe coloana (SP-09).
    DECLARE @FromUtc datetime2(0) = CAST(CAST(@From AS datetime2(0)) AT TIME ZONE N'GTB Standard Time' AT TIME ZONE 'UTC' AS datetime2(0)),
            @ToUtc   datetime2(0) = CAST(CAST(DATEADD(DAY, 1, @To) AS datetime2(0)) AT TIME ZONE N'GTB Standard Time' AT TIME ZONE 'UTC' AS datetime2(0));

    -- Luna e a zilei Romaniei a referintei.
    SELECT w.Id AS WarehouseId, w.Code AS WarehouseCode, w.DimensionValueId AS WarehouseDimensionId,
        DATEFROMPARTS(YEAR(r.RefDate), MONTH(r.RefDate), 1) AS Month,
        COUNT(DISTINCT c.Id) AS Counts, COUNT(*) AS KeyLines, SUM(CASE WHEN d.DiffQty = 0 THEN 1 ELSE 0 END) AS ExactLines,
        CAST(ROUND(100.0 * SUM(CASE WHEN d.DiffQty = 0 THEN 1 ELSE 0 END) / COUNT(*), 2) AS decimal(5,2)) AS AccuracyPct,
        SUM(ABS(d.DiffValue)) AS AbsDiffValue, SUM(d.DiffValue) AS NetDiffValue
    FROM inv.InventoryCount AS c
    JOIN inv.Warehouse AS w ON w.Id = c.WarehouseId
    JOIN inv.InventoryDifference AS d ON d.InventoryCountId = c.Id AND d.IsForeignSerial = 0
    CROSS APPLY (SELECT CAST(CAST(c.ReferenceAt AS datetime2(3)) AT TIME ZONE 'UTC' AT TIME ZONE N'GTB Standard Time' AS date) AS RefDate) AS r
    WHERE c.CompanyId = @CompanyId AND c.Status = 5 AND c.ReferenceAt >= @FromUtc AND c.ReferenceAt < @ToUtc
      AND (@WarehouseId IS NULL OR c.WarehouseId = @WarehouseId)
    GROUP BY w.Id, w.Code, w.DimensionValueId, DATEFROMPARTS(YEAR(r.RefDate), MONTH(r.RefDate), 1)
    ORDER BY w.Code, Month;
END;
