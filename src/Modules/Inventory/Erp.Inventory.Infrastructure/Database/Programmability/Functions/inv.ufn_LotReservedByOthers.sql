CREATE OR ALTER FUNCTION inv.ufn_LotReservedByOthers (@WarehouseId int, @DepotKey int, @ItemVariantId int, @LotId int, @SourceModule varchar(20),
    @OwnSourceLineId bigint)
RETURNS TABLE
AS
RETURN
    -- Cantitatea unui lot rezervata specific pentru alte linii (02.05, S5 regula 3): rezervatul specific al randului de sold, fara rezervarea
    -- ferma deschisa a liniei @OwnSourceLineId (din modulul @SourceModule, sau din orice modul daca e NULL).
    SELECT CAST(s.ReservedQty - ISNULL((SELECT SUM(r.QtyReserved - r.QtyConsumed - r.QtyReleased) FROM inv.Reservation AS r
                                        WHERE r.SourceLineId = @OwnSourceLineId AND (@SourceModule IS NULL OR r.SourceModule = @SourceModule)
                                          AND r.Kind = 1 AND r.Status IN (1, 2, 3, 7) AND r.WarehouseId = @WarehouseId AND r.DepotKey = @DepotKey
                                          AND r.ItemVariantId = @ItemVariantId AND r.LotId = @LotId), 0) AS decimal(19,6)) AS Qty
    FROM inv.Stock AS s
    WHERE s.WarehouseId = @WarehouseId AND s.DepotKey = @DepotKey AND s.ItemVariantId = @ItemVariantId AND s.LotKey = @LotId AND s.ReservedQty > 0;
