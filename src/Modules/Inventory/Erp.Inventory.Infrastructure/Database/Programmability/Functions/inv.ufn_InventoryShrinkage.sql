CREATE OR ALTER FUNCTION inv.ufn_InventoryShrinkage (@InventoryCountId bigint)
RETURNS TABLE
AS
RETURN
    -- Perisabilitatea admisa pe articol (02.05, S6 3.5): norma valabila la data de referinta (pe articol inaintea grupei, pe tipul gestiunii
    -- inaintea normei generale, cea mai recenta), baza din perioada de la inventarul finalizat anterior al gestiunii (sau de la inceput) pana la
    -- data de referinta: 1 iesirile cantitative (fara minusurile de inventar si iesirile corectiilor de lot), 2 stocul mediu (media soldului de
    -- la inceputul si de la sfarsitul perioadei). Admis = procent × baza; aplicat = perisabilitatea stabilita pe diferentele articolului.
    WITH c AS (
        SELECT c.Id, c.WarehouseId, w.Kind AS WarehouseKind, w.CompanyId, CAST(CAST(c.ReferenceAt AS datetime2(3)) AT TIME ZONE 'UTC' AT TIME ZONE N'E. Europe Standard Time' AS date) AS RefDate,
            (SELECT CAST(CAST(MAX(p.ReferenceAt) AS datetime2(3)) AT TIME ZONE 'UTC' AT TIME ZONE N'E. Europe Standard Time' AS date) FROM inv.InventoryCount AS p
             WHERE p.WarehouseId = c.WarehouseId AND p.Status = 5 AND p.Id <> c.Id AND p.ReferenceAt < c.ReferenceAt
               AND (c.PreviousCountId IS NULL OR p.Id = c.PreviousCountId)) AS FromDate
        FROM inv.InventoryCount AS c
        JOIN inv.Warehouse AS w ON w.Id = c.WarehouseId
        WHERE c.Id = @InventoryCountId
    ),
    v AS (
        SELECT d.ItemVariantId,
            SUM(CASE WHEN d.DiffQty < 0 THEN -d.DiffQty ELSE 0 END) AS MinusQty,
            SUM(d.ShrinkageQty) AS ShrinkageQty
        FROM inv.InventoryDifference AS d
        WHERE d.InventoryCountId = @InventoryCountId AND d.IsForeignSerial = 0
        GROUP BY d.ItemVariantId
    )
    SELECT v.ItemVariantId, n.Id AS ShrinkageNormId, n.[Percent], n.Base, n.LegalReference, c.FromDate, c.RefDate,
        ISNULL(b.BaseQty, 0) AS BaseQty,
        CAST(ISNULL(ROUND(n.[Percent] * ISNULL(b.BaseQty, 0) / 100, 6), 0) AS decimal(19,6)) AS AdmittedQty,
        v.MinusQty, v.ShrinkageQty
    FROM v
    CROSS JOIN c
    JOIN core.ItemVariant AS iv ON iv.Id = v.ItemVariantId
    JOIN core.Item AS i ON i.Id = iv.ItemId
    OUTER APPLY (
        SELECT TOP (1) n.Id, n.[Percent], n.Base, n.LegalReference
        FROM inv.ShrinkageNorm AS n
        WHERE n.CompanyId = c.CompanyId AND (n.ItemId = i.Id OR n.ItemGroupId = i.ItemGroupId)
          AND (n.WarehouseKind IS NULL OR n.WarehouseKind = c.WarehouseKind)
          AND n.ValidFrom <= c.RefDate AND (n.ValidTo IS NULL OR n.ValidTo >= c.RefDate)
        ORDER BY CASE WHEN n.ItemId IS NOT NULL THEN 0 ELSE 1 END, CASE WHEN n.WarehouseKind IS NOT NULL THEN 0 ELSE 1 END, n.ValidFrom DESC
    ) AS n
    OUTER APPLY (
        SELECT CASE n.Base
            WHEN 1 THEN (SELECT SUM(-m.QtyBase) FROM inv.StockMovement AS m JOIN inv.MovementType AS t ON t.Id = m.MovementTypeId
                         WHERE m.WarehouseId = c.WarehouseId AND m.ItemVariantId = v.ItemVariantId AND m.QtyBase < 0
                           AND t.Code NOT IN ('COUNT_MINUS', 'LOT_CHANGE_OUT')
                           AND m.MovementDate <= c.RefDate AND (c.FromDate IS NULL OR m.MovementDate > c.FromDate))
            WHEN 2 THEN ((SELECT ISNULL(SUM(m.QtyBase), 0) FROM inv.StockMovement AS m
                          WHERE m.WarehouseId = c.WarehouseId AND m.ItemVariantId = v.ItemVariantId AND c.FromDate IS NOT NULL AND m.MovementDate <= c.FromDate)
                       + (SELECT ISNULL(SUM(m.QtyBase), 0) FROM inv.StockMovement AS m
                          WHERE m.WarehouseId = c.WarehouseId AND m.ItemVariantId = v.ItemVariantId AND m.MovementDate <= c.RefDate)) / 2
            END AS BaseQty
    ) AS b;
