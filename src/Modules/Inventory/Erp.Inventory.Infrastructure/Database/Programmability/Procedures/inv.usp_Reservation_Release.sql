CREATE OR ALTER PROCEDURE inv.usp_Reservation_Release
    @CompanyId    int,
    @SourceModule varchar(20),
    @SourceLineId bigint,
    @ReleaseReason tinyint,
    @Reason       nvarchar(400) = NULL,
    @UserId       int
AS
BEGIN
    -- Eliberarea rezervarilor unei linii (02.05, S5 3.2, 3.6; IStockLedger.ReleaseAsync): linia anulata, redusa, eliberarea manuala sau
    -- expirarea. Cantitatea blocata ramasa se elibereaza (QtyReleased), rezervarea trece in Anulata (sau Expirata, @ReleaseReason = 4).
    -- Idempotenta: o linie ale carei rezervari sunt deja inchise nu intoarce nimic; o linie fara nicio rezervare: 54555.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Now datetime2(3) = SYSUTCDATETIME();
    DECLARE @Target tinyint = CASE WHEN @ReleaseReason = 4 THEN 5 ELSE 6 END;
    DECLARE @Rows TABLE (Id bigint PRIMARY KEY, Kind tinyint, WarehouseId int, DepotKey int, ItemVariantId int, LotId int, SerialId int, OpenQty decimal(19,6));

    INSERT INTO @Rows
    SELECT Id, Kind, WarehouseId, DepotKey, ItemVariantId, LotId, SerialId, QtyReserved - QtyConsumed - QtyReleased
    FROM inv.Reservation WITH (UPDLOCK, ROWLOCK)
    WHERE SourceModule = @SourceModule AND SourceLineId = @SourceLineId AND CompanyId = @CompanyId AND Status IN (1, 2, 3, 7);

    IF NOT EXISTS (SELECT 1 FROM @Rows)
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM inv.Reservation WHERE SourceModule = @SourceModule AND SourceLineId = @SourceLineId AND CompanyId = @CompanyId)
            THROW 54555, N'Linia nu are rezervare.', 1;
        SELECT r.Id AS ReservationId, r.SourceModule, r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId, r.WarehouseId, r.DepotId, r.ItemVariantId,
            r.LotId, r.SerialId, r.Kind, r.QtyRequested, CAST(0 AS decimal(19,6)) AS QtyReserved, r.QtyWaiting, r.QtyConsumed, r.Status, CAST(0 AS tinyint) AS Action,
            CAST(0 AS decimal(19,6)) AS QtyFreed
        FROM inv.Reservation AS r WHERE 1 = 0;
        RETURN;
    END;

    -- Intai randurile de sold (rezervarile specifice), apoi rezervatul generic, in ordinea inregistrarii miscarilor.
    UPDATE s SET ReservedQty = s.ReservedQty - x.Qty
    FROM inv.Stock AS s
    JOIN (SELECT WarehouseId, DepotKey, ItemVariantId, ISNULL(LotId, 0) AS LotKey, SUM(OpenQty) AS Qty FROM @Rows
          WHERE Kind = 1 AND OpenQty > 0 AND (LotId IS NOT NULL OR SerialId IS NOT NULL) GROUP BY WarehouseId, DepotKey, ItemVariantId, ISNULL(LotId, 0)) AS x
        ON x.WarehouseId = s.WarehouseId AND x.DepotKey = s.DepotKey AND x.ItemVariantId = s.ItemVariantId AND x.LotKey = s.LotKey;
    UPDATE b SET GenericReservedQty = b.GenericReservedQty - x.Qty, ModifiedAt = @Now
    FROM inv.ReservationBalance AS b
    JOIN (SELECT WarehouseId, DepotKey, ItemVariantId, SUM(OpenQty) AS Qty FROM @Rows
          WHERE Kind = 1 AND OpenQty > 0 AND LotId IS NULL AND SerialId IS NULL GROUP BY WarehouseId, DepotKey, ItemVariantId) AS x
        ON x.WarehouseId = b.WarehouseId AND x.DepotKey = b.DepotKey AND x.ItemVariantId = b.ItemVariantId;

    UPDATE r SET QtyReleased = r.QtyReleased + x.OpenQty, Status = @Target, ModifiedAt = @Now, ModifiedBy = @UserId
    FROM inv.Reservation AS r JOIN @Rows AS x ON x.Id = r.Id;

    INSERT INTO inv.ReservationLog (ReservationId, Action, QtyDelta, QtyReserved, QtyWaiting, QtyConsumed, Status, Reason, CreatedBy)
    SELECT r.Id, CASE WHEN @Target = 5 THEN 5 ELSE 6 END, -x.OpenQty, r.QtyReserved, r.QtyWaiting, r.QtyConsumed, r.Status, @Reason, @UserId
    FROM inv.Reservation AS r JOIN @Rows AS x ON x.Id = r.Id;

    SELECT r.Id AS ReservationId, r.SourceModule, r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId, r.WarehouseId, r.DepotId, r.ItemVariantId, r.LotId,
        r.SerialId, r.Kind, r.QtyRequested, r.QtyReserved - r.QtyConsumed - r.QtyReleased AS QtyReserved, r.QtyWaiting, r.QtyConsumed, r.Status,
        CAST(CASE WHEN @Target = 5 THEN 5 ELSE 6 END AS tinyint) AS Action, CAST(CASE WHEN x.Kind = 1 THEN x.OpenQty ELSE 0 END AS decimal(19,6)) AS QtyFreed
    FROM @Rows AS x JOIN inv.Reservation AS r ON r.Id = x.Id
    ORDER BY r.Id;
END;
