CREATE OR ALTER PROCEDURE inv.usp_StockRotation_Report
    @CompanyId   int,
    @From        date,
    @To          date,
    @WarehouseId int = NULL
AS
BEGIN
    -- Datele rotatiei stocului (02.05, S7 3.1) pe gestiune si varianta, cu grupa articolului: stocul la inceput (sfarsitul zilei dinainte) si la
    -- sfarsit (ufn_StockAtDate) si consumul din perioada la cost: vanzarile, vanzarile POS, consumurile, iesirile in productie si descarcarile,
    -- minus retururile de la clienti. Transferurile, inventarul, schimbarile de lot si custodia nu sunt consum. Rotatiile si zilele de stoc le
    -- calculeaza aplicatia pe nivelul cerut (SKU, grupa, gestiune), dupa drepturile pe gestiuni.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Before date = DATEADD(DAY, -1, @From);

    CREATE TABLE #r (WarehouseId int NOT NULL, ItemVariantId int NOT NULL, OpeningQty decimal(19,6) NOT NULL, OpeningValue decimal(19,2) NOT NULL,
        ClosingQty decimal(19,6) NOT NULL, ClosingValue decimal(19,2) NOT NULL, ConsumedQty decimal(19,6) NOT NULL, ConsumedValue decimal(19,2) NOT NULL);

    INSERT INTO #r
    SELECT WarehouseId, ItemVariantId, SUM(OQ), SUM(OV), SUM(CQ), SUM(CV), SUM(UQ), SUM(UV)
    FROM (
        SELECT WarehouseId, ItemVariantId, Qty AS OQ, Value AS OV, 0 AS CQ, 0 AS CV, 0 AS UQ, 0 AS UV FROM inv.ufn_StockAtDate(@CompanyId, @Before)
        UNION ALL
        SELECT WarehouseId, ItemVariantId, 0, 0, Qty, Value, 0, 0 FROM inv.ufn_StockAtDate(@CompanyId, @To)
        UNION ALL
        SELECT m.WarehouseId, m.ItemVariantId, 0, 0, 0, 0, -m.QtyBase, -m.CostAmount
        FROM inv.StockMovement AS m JOIN inv.MovementType AS t ON t.Id = m.MovementTypeId
        WHERE m.CompanyId = @CompanyId AND m.MovementDate BETWEEN @From AND @To
          AND t.Code IN ('ISSUE_SALE', 'POS_SALE', 'CONSUMPTION', 'PRODUCTION_OUT', 'UNLOAD', 'RETURN_FROM_CUSTOMER')
    ) AS x
    WHERE @WarehouseId IS NULL OR x.WarehouseId = @WarehouseId
    GROUP BY WarehouseId, ItemVariantId;

    SELECT r.WarehouseId, w.Code AS WarehouseCode, w.Name AS WarehouseName, w.DimensionValueId AS WarehouseDimensionId, r.ItemVariantId, v.Code AS VariantCode,
        v.Name AS VariantName, u.Code AS BaseUomCode, i.ItemGroupId, g.Code AS GroupCode, g.Name AS GroupName, r.OpeningQty, r.OpeningValue, r.ClosingQty,
        r.ClosingValue, r.ConsumedQty, r.ConsumedValue
    FROM #r AS r
    JOIN inv.Warehouse AS w ON w.Id = r.WarehouseId
    JOIN core.ItemVariant AS v ON v.Id = r.ItemVariantId
    JOIN core.Item AS i ON i.Id = v.ItemId
    LEFT JOIN core.UnitOfMeasure AS u ON u.Id = i.BaseUomId
    LEFT JOIN core.ItemGroup AS g ON g.Id = i.ItemGroupId
    WHERE w.Kind <> 4 AND (r.OpeningQty <> 0 OR r.ClosingQty <> 0 OR r.ConsumedQty <> 0 OR r.OpeningValue <> 0 OR r.ClosingValue <> 0)
    ORDER BY w.Code, v.Code;
END;
