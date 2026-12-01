CREATE OR ALTER FUNCTION inv.ufn_InventoryFrozenKey (@WarehouseId int, @ItemVariantId int)
RETURNS TABLE
AS
RETURN
    -- Inventarele in numarare care ingheata o cheie (02.05, S6 regula 5): modul 1 toata gestiunea (blocata si prin Warehouse.IsBlocked), modul 2
    -- doar articolele din perimetru (toata gestiunea, variantele sau grupele de articole alese). Modul 3 nu ingheata nimic.
    SELECT c.Id AS InventoryCountId, c.Number, c.FreezeMode
    FROM inv.InventoryCount AS c
    WHERE c.WarehouseId = @WarehouseId AND c.Status = 2 AND c.FreezeMode IN (1, 2)
      AND (c.FreezeMode = 1 OR c.ScopeKind = 1
           OR EXISTS (SELECT 1 FROM inv.InventoryCountScope AS s WHERE s.InventoryCountId = c.Id AND s.ItemVariantId = @ItemVariantId)
           OR EXISTS (SELECT 1 FROM inv.InventoryCountScope AS s JOIN core.Item AS i ON i.ItemGroupId = s.ItemGroupId
                      JOIN core.ItemVariant AS v ON v.ItemId = i.Id
                      WHERE s.InventoryCountId = c.Id AND v.Id = @ItemVariantId));
