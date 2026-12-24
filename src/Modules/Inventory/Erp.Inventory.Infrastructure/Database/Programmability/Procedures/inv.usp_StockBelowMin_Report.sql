CREATE OR ALTER PROCEDURE inv.usp_StockBelowMin_Report
    @CompanyId     int,
    @WarehouseId   int = NULL,
    @ItemVariantId int = NULL
AS
BEGIN
    -- Candidatii raportului de stoc sub minim (02.05, S7 3.5): perechile gestiune–varianta cu minim, stocul lor si minimul/maximul efectiv:
    -- setarea pe gestiune a variantei, apoi pe gestiune a articolului (inv.ItemWarehouseSettings), apoi a articolului pe firma
    -- (inv.ItemStockSettings), aceasta din urma pe gestiunile cu stoc ale variantei si pe gestiunea implicita. Disponibilul proiectat si
    -- propunerea le calculeaza aplicatia (S5). Custodia si articolele nelistate pe gestiune nu intra; cel mult 5000 de perechi.
    -- Cifrele (SP-29), gestiunea (Kind): 4 custodie. Soldul se cauta cu firma in filtru, pe IX_Stock_ItemVariantId (CompanyId, ItemVariantId) (SQL-16c, R151).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    CREATE TABLE #c (WarehouseId int NOT NULL, ItemVariantId int NOT NULL, PRIMARY KEY (WarehouseId, ItemVariantId));

    INSERT INTO #c
    SELECT DISTINCT x.WarehouseId, v.Id
    FROM inv.ItemWarehouseSettings AS x
    JOIN core.ItemVariant AS v ON v.ItemId = x.ItemId AND (x.ItemVariantId IS NULL OR x.ItemVariantId = v.Id)
    JOIN inv.Warehouse AS w ON w.Id = x.WarehouseId AND w.CompanyId = @CompanyId
    WHERE (x.MinQty IS NOT NULL OR x.MaxQty IS NOT NULL);

    INSERT INTO #c
    SELECT DISTINCT k.WarehouseId, k.ItemVariantId
    FROM (
        SELECT s.WarehouseId, s.ItemVariantId FROM inv.Stock AS s
        JOIN core.ItemVariant AS v ON v.Id = s.ItemVariantId
        JOIN inv.ItemStockSettings AS iss ON iss.CompanyId = @CompanyId AND iss.ItemId = v.ItemId AND iss.MinQty IS NOT NULL
        WHERE s.CompanyId = @CompanyId
        UNION
        SELECT iss.DefaultWarehouseId, v.Id FROM inv.ItemStockSettings AS iss
        JOIN core.ItemVariant AS v ON v.ItemId = iss.ItemId
        WHERE iss.CompanyId = @CompanyId AND iss.MinQty IS NOT NULL AND iss.DefaultWarehouseId IS NOT NULL
    ) AS k
    WHERE NOT EXISTS (SELECT 1 FROM #c AS c WHERE c.WarehouseId = k.WarehouseId AND c.ItemVariantId = k.ItemVariantId);

    SELECT TOP (5000) c.WarehouseId, w.Code AS WarehouseCode, w.Name AS WarehouseName, w.DimensionValueId AS WarehouseDimensionId, c.ItemVariantId,
        v.Code AS VariantCode, v.Name AS VariantName, u.Code AS BaseUomCode, ISNULL(st.Qty, 0) AS OnHand,
        COALESCE(xv.MinQty, xi.MinQty, iss.MinQty) AS MinQty, COALESCE(xv.MaxQty, xi.MaxQty, iss.MaxQty) AS MaxQty
    FROM #c AS c
    JOIN inv.Warehouse AS w ON w.Id = c.WarehouseId
    JOIN core.ItemVariant AS v ON v.Id = c.ItemVariantId
    JOIN core.Item AS i ON i.Id = v.ItemId
    LEFT JOIN core.UnitOfMeasure AS u ON u.Id = i.BaseUomId
    LEFT JOIN inv.ItemWarehouseSettings AS xv ON xv.WarehouseId = c.WarehouseId AND xv.ItemId = i.Id AND xv.ItemVariantId = c.ItemVariantId
    LEFT JOIN inv.ItemWarehouseSettings AS xi ON xi.WarehouseId = c.WarehouseId AND xi.ItemId = i.Id AND xi.ItemVariantId IS NULL
    LEFT JOIN inv.ItemStockSettings AS iss ON iss.CompanyId = @CompanyId AND iss.ItemId = i.Id
    OUTER APPLY (SELECT SUM(s.QtyOnHand) AS Qty FROM inv.Stock AS s WHERE s.CompanyId = @CompanyId AND s.WarehouseId = c.WarehouseId AND s.ItemVariantId = c.ItemVariantId) AS st
    WHERE w.Kind <> 4 AND ISNULL(xv.IsListed, ISNULL(xi.IsListed, 1)) = 1
      AND COALESCE(xv.MinQty, xi.MinQty, iss.MinQty) IS NOT NULL
      AND (@WarehouseId IS NULL OR c.WarehouseId = @WarehouseId) AND (@ItemVariantId IS NULL OR c.ItemVariantId = @ItemVariantId)
    ORDER BY w.Code, v.Code;
END;
