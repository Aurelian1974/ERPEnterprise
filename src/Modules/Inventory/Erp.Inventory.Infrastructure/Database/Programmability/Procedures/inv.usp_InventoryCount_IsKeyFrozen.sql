CREATE OR ALTER PROCEDURE inv.usp_InventoryCount_IsKeyFrozen
    @WarehouseId   int,
    @ItemVariantId int
AS
BEGIN
    -- O cheie e inghetata de un inventar in numarare (02.05, S6 regula 5, 6; portul IInventoryCountQuery, pentru WMS si POS): modul 1 (gestiunea)
    -- sau modul 2 cu articolul in perimetru.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM inv.ufn_InventoryFrozenKey(@WarehouseId, @ItemVariantId)) THEN 1 ELSE 0 END AS bit) AS IsFrozen;
END;
