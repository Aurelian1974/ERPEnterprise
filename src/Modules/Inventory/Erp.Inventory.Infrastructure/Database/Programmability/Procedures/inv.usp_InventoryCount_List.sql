CREATE OR ALTER PROCEDURE inv.usp_InventoryCount_List
    @CompanyId   int,
    @WarehouseId int = NULL,
    @OpenOnly    bit = 0
AS
BEGIN
    -- Inventarele firmei (02.05, S6 3.1; macheta s6-01), cele mai noi intai, cu progresul numararii (cheile numarate in runda 1 din instantaneu).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT c.Id, c.Uid, c.Number, c.WarehouseId, w.Code AS WarehouseCode, w.DimensionValueId AS WarehouseDimensionId, c.CountType, c.ScopeKind, c.FreezeMode,
        c.IsBlind, c.ReferenceAt, c.Status, c.CreatedAt,
        (SELECT COUNT(*) FROM inv.InventorySnapshot AS s WHERE s.InventoryCountId = c.Id) AS BookKeys,
        (SELECT COUNT(*) FROM inv.InventorySnapshot AS s WHERE s.InventoryCountId = c.Id
            AND EXISTS (SELECT 1 FROM inv.InventoryCountLine AS l WHERE l.InventoryCountId = c.Id AND l.Round = 1 AND l.ItemVariantId = s.ItemVariantId
                        AND l.LotKey = s.LotKey AND l.SerialKey = s.SerialKey AND l.BinKey = s.BinKey AND l.NewLotKey = N'|')) AS CountedKeys
    FROM inv.InventoryCount AS c
    JOIN inv.Warehouse AS w ON w.Id = c.WarehouseId
    WHERE c.CompanyId = @CompanyId AND (@WarehouseId IS NULL OR c.WarehouseId = @WarehouseId) AND (@OpenOnly = 0 OR c.Status IN (1, 2, 3, 4))
    ORDER BY c.CreatedAt DESC, c.Id DESC;
END;
