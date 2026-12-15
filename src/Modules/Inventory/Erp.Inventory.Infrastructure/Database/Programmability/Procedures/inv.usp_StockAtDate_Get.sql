CREATE OR ALTER PROCEDURE inv.usp_StockAtDate_Get
    @CompanyId      int,
    @AtDate         date,
    @WarehouseId    int = NULL,
    @ItemVariantId  int = NULL,
    @ByLot          bit = 0,
    @IncludeCustody bit = 0
AS
BEGIN
    -- Stocul la o data (02.05, S7 3.1; macheta s7-07): pe gestiune, varianta si, cu @ByLot, pe lot, cantitatea si valoarea de la sfarsitul zilei,
    -- cu metoda de evaluare a articolului. Custodia doar la cerere. Randurile fara cantitate si fara valoare nu se intorc.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT s.WarehouseId, w.Code AS WarehouseCode, w.Name AS WarehouseName, w.DimensionValueId AS WarehouseDimensionId, s.ItemVariantId, v.Code AS VariantCode,
        v.Name AS VariantName, u.Code AS BaseUomCode, CASE WHEN @ByLot = 1 THEN NULLIF(s.LotKey, 0) END AS LotId,
        CASE WHEN @ByLot = 1 THEN lot.LotCode END AS LotCode, CASE WHEN @ByLot = 1 THEN lot.ExpiryDate END AS ExpiryDate,
        iss.ValuationMethod, SUM(s.Qty) AS Qty, SUM(s.Value) AS Value
    FROM inv.ufn_StockAtDate(@CompanyId, @AtDate) AS s
    JOIN inv.Warehouse AS w ON w.Id = s.WarehouseId
    JOIN core.ItemVariant AS v ON v.Id = s.ItemVariantId
    JOIN core.Item AS i ON i.Id = v.ItemId
    LEFT JOIN core.UnitOfMeasure AS u ON u.Id = i.BaseUomId
    LEFT JOIN inv.Lot AS lot ON lot.Id = NULLIF(s.LotKey, 0)
    LEFT JOIN inv.ItemStockSettings AS iss ON iss.CompanyId = @CompanyId AND iss.ItemId = i.Id
    WHERE (@WarehouseId IS NULL OR s.WarehouseId = @WarehouseId) AND (@ItemVariantId IS NULL OR s.ItemVariantId = @ItemVariantId)
      AND (@IncludeCustody = 1 OR w.Kind <> 4)
    GROUP BY s.WarehouseId, w.Code, w.Name, w.DimensionValueId, s.ItemVariantId, v.Code, v.Name, u.Code, CASE WHEN @ByLot = 1 THEN NULLIF(s.LotKey, 0) END,
        CASE WHEN @ByLot = 1 THEN lot.LotCode END, CASE WHEN @ByLot = 1 THEN lot.ExpiryDate END, iss.ValuationMethod
    HAVING SUM(s.Qty) <> 0 OR SUM(s.Value) <> 0
    ORDER BY w.Code, v.Code, LotCode;
END;
