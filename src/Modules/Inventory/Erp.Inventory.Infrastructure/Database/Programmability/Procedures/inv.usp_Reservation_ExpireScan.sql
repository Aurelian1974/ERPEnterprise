CREATE OR ALTER PROCEDURE inv.usp_Reservation_ExpireScan
    @CompanyId int,
    @Now       datetime2(0),
    @UserId    int
AS
BEGIN
    -- Jobul orar al rezervarilor (02.05, S5 3.2; decizia 3), pe o firma:
    --   1. rezervarile nefinalizate cu ExpiresAt depasit trec in Expirata; cantitatea blocata se elibereaza (alocarea catre cererile in asteptare
    --      o face apelantul, pe cheile intoarse);
    --   2. rezervarile ferme care expira in urmatoarele ReservationWarnDays zile si n-au fost avertizate se marcheaza (ExpiryWarnedAt), pentru
    --      notificarea agentului; prelungirea le poate avertiza din nou.
    -- Intoarce: rezervarile expirate (ca la eliberare), apoi cele de avertizat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Rows TABLE (Id bigint PRIMARY KEY, Kind tinyint, WarehouseId int, DepotKey int, ItemVariantId int, LotId int, SerialId int, OpenQty decimal(19,6));
    INSERT INTO @Rows
    SELECT Id, Kind, WarehouseId, DepotKey, ItemVariantId, LotId, SerialId, QtyReserved - QtyConsumed - QtyReleased
    FROM inv.Reservation WITH (UPDLOCK, ROWLOCK)
    WHERE CompanyId = @CompanyId AND Status IN (1, 2, 3, 7) AND ExpiresAt IS NOT NULL AND ExpiresAt <= @Now;

    DECLARE @Stamp datetime2(3) = SYSUTCDATETIME();
    UPDATE s SET ReservedQty = s.ReservedQty - x.Qty
    FROM inv.Stock AS s
    JOIN (SELECT WarehouseId, DepotKey, ItemVariantId, ISNULL(LotId, 0) AS LotKey, SUM(OpenQty) AS Qty FROM @Rows
          WHERE Kind = 1 AND OpenQty > 0 AND (LotId IS NOT NULL OR SerialId IS NOT NULL) GROUP BY WarehouseId, DepotKey, ItemVariantId, ISNULL(LotId, 0)) AS x
        ON x.WarehouseId = s.WarehouseId AND x.DepotKey = s.DepotKey AND x.ItemVariantId = s.ItemVariantId AND x.LotKey = s.LotKey;
    UPDATE b SET GenericReservedQty = b.GenericReservedQty - x.Qty, ModifiedAt = @Stamp
    FROM inv.ReservationBalance AS b
    JOIN (SELECT WarehouseId, DepotKey, ItemVariantId, SUM(OpenQty) AS Qty FROM @Rows
          WHERE Kind = 1 AND OpenQty > 0 AND LotId IS NULL AND SerialId IS NULL GROUP BY WarehouseId, DepotKey, ItemVariantId) AS x
        ON x.WarehouseId = b.WarehouseId AND x.DepotKey = b.DepotKey AND x.ItemVariantId = b.ItemVariantId;

    UPDATE r SET QtyReleased = r.QtyReleased + x.OpenQty, Status = 5, ModifiedAt = @Stamp, ModifiedBy = @UserId
    FROM inv.Reservation AS r JOIN @Rows AS x ON x.Id = r.Id;
    INSERT INTO inv.ReservationLog (ReservationId, Action, QtyDelta, QtyReserved, QtyWaiting, QtyConsumed, Status, Reason, CreatedBy)
    SELECT r.Id, 5, -x.OpenQty, r.QtyReserved, r.QtyWaiting, r.QtyConsumed, r.Status, N'Rezervarea a expirat.', @UserId
    FROM inv.Reservation AS r JOIN @Rows AS x ON x.Id = r.Id;

    SELECT r.Id AS ReservationId, r.SourceModule, r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId, r.WarehouseId, r.DepotId, r.ItemVariantId, r.LotId,
        r.SerialId, r.Kind, r.QtyRequested, CAST(0 AS decimal(19,6)) AS QtyReserved, r.QtyWaiting, r.QtyConsumed, r.Status, CAST(5 AS tinyint) AS Action,
        CAST(CASE WHEN x.Kind = 1 THEN x.OpenQty ELSE 0 END AS decimal(19,6)) AS QtyFreed
    FROM @Rows AS x JOIN inv.Reservation AS r ON r.Id = x.Id
    ORDER BY r.Id;

    -- 2. Avertizarea.
    DECLARE @WarnDays tinyint = ISNULL((SELECT ReservationWarnDays FROM inv.StockSettings WHERE CompanyId = @CompanyId), 2);
    DECLARE @Warn TABLE (Id bigint PRIMARY KEY);
    UPDATE r SET ExpiryWarnedAt = @Stamp
    OUTPUT inserted.Id INTO @Warn
    FROM inv.Reservation AS r
    WHERE r.CompanyId = @CompanyId AND r.Kind = 1 AND r.Status IN (1, 2, 3, 7) AND r.ExpiresAt > @Now AND r.ExpiresAt <= DATEADD(DAY, @WarnDays, @Now)
      AND r.ExpiryWarnedAt IS NULL AND @WarnDays > 0;

    SELECT r.Id AS ReservationId, r.SourceModule, r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId, r.WarehouseId, r.ItemVariantId,
        r.QtyReserved - r.QtyConsumed - r.QtyReleased AS QtyReserved, r.QtyWaiting, r.ExpiresAt
    FROM @Warn AS w JOIN inv.Reservation AS r ON r.Id = w.Id
    ORDER BY r.ExpiresAt, r.Id;
END;
