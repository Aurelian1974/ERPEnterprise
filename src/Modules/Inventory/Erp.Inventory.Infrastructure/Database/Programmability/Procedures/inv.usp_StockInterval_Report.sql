CREATE OR ALTER PROCEDURE inv.usp_StockInterval_Report
    @CompanyId      int,
    @From           date,
    @To             date,
    @WarehouseId    int = NULL,
    @ItemVariantId  int = NULL,
    @Level          tinyint = 2,     -- 1 gestiune (balanta de stocuri), 2 gestiune si SKU, 3 gestiune, SKU si lot
    @IncludeCustody bit = 0
AS
BEGIN
    -- Stocul pe interval si balanta de stocuri (02.05, S7 3.1; machetele s7-01, s7-08): pe nivelul cerut, stocul initial (sfarsitul zilei dinaintea
    -- intervalului), intrarile si iesirile (cantitate si valoare, pe data miscarii), ajustarile de cost (pe data contabila) si stocul final, cu
    -- stoc final = stoc initial + intrari − iesiri (+ ajustari la valoare).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Before date = DATEADD(DAY, -1, @From);

    WITH x AS (
        SELECT o.WarehouseId, o.ItemVariantId, o.LotKey, o.Qty AS OpeningQty, o.Value AS OpeningValue, 0 AS InQty, 0 AS InValue, 0 AS OutQty, 0 AS OutValue,
            0 AS AdjustValue
        FROM inv.ufn_StockAtDate(@CompanyId, @Before) AS o
        UNION ALL
        SELECT m.WarehouseId, m.ItemVariantId, ISNULL(m.LotId, 0), 0, 0, CASE WHEN m.QtyBase > 0 THEN m.QtyBase ELSE 0 END,
            CASE WHEN m.QtyBase > 0 THEN m.CostAmount ELSE 0 END, CASE WHEN m.QtyBase < 0 THEN -m.QtyBase ELSE 0 END,
            CASE WHEN m.QtyBase < 0 THEN -m.CostAmount ELSE 0 END, 0
        FROM inv.StockMovement AS m
        WHERE m.CompanyId = @CompanyId AND m.MovementDate BETWEEN @From AND @To
        UNION ALL
        SELECT c.WarehouseId, c.ItemVariantId, ISNULL(c.LotId, 0), 0, 0, 0, 0, 0, 0, c.Amount
        FROM inv.CostAdjustment AS c
        WHERE c.CompanyId = @CompanyId AND c.InStock = 1 AND c.AccountingDate BETWEEN @From AND @To
    ),
    g AS (
        SELECT x.WarehouseId, CASE WHEN @Level >= 2 THEN x.ItemVariantId END AS ItemVariantId, CASE WHEN @Level = 3 THEN NULLIF(x.LotKey, 0) END AS LotId,
            SUM(x.OpeningQty) AS OpeningQty, SUM(x.OpeningValue) AS OpeningValue, SUM(x.InQty) AS InQty, SUM(x.InValue) AS InValue, SUM(x.OutQty) AS OutQty,
            SUM(x.OutValue) AS OutValue, SUM(x.AdjustValue) AS AdjustValue
        FROM x
        JOIN inv.Warehouse AS w ON w.Id = x.WarehouseId
        WHERE (@WarehouseId IS NULL OR x.WarehouseId = @WarehouseId) AND (@ItemVariantId IS NULL OR x.ItemVariantId = @ItemVariantId)
          AND (@IncludeCustody = 1 OR w.Kind <> 4)
        GROUP BY x.WarehouseId, CASE WHEN @Level >= 2 THEN x.ItemVariantId END, CASE WHEN @Level = 3 THEN NULLIF(x.LotKey, 0) END
    )
    SELECT g.WarehouseId, w.Code AS WarehouseCode, w.Name AS WarehouseName, w.DimensionValueId AS WarehouseDimensionId, g.ItemVariantId, v.Code AS VariantCode,
        v.Name AS VariantName, u.Code AS BaseUomCode, g.LotId, lot.LotCode, g.OpeningQty, g.OpeningValue, g.InQty, g.InValue, g.OutQty, g.OutValue, g.AdjustValue,
        g.OpeningQty + g.InQty - g.OutQty AS ClosingQty, g.OpeningValue + g.InValue - g.OutValue + g.AdjustValue AS ClosingValue
    FROM g
    JOIN inv.Warehouse AS w ON w.Id = g.WarehouseId
    LEFT JOIN core.ItemVariant AS v ON v.Id = g.ItemVariantId
    LEFT JOIN core.Item AS i ON i.Id = v.ItemId
    LEFT JOIN core.UnitOfMeasure AS u ON u.Id = i.BaseUomId
    LEFT JOIN inv.Lot AS lot ON lot.Id = g.LotId
    WHERE g.OpeningQty <> 0 OR g.OpeningValue <> 0 OR g.InQty <> 0 OR g.OutQty <> 0 OR g.InValue <> 0 OR g.OutValue <> 0 OR g.AdjustValue <> 0
    ORDER BY w.Code, v.Code, lot.LotCode;
END;
