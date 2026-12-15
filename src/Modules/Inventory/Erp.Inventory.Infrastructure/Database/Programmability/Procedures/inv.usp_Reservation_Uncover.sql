CREATE OR ALTER PROCEDURE inv.usp_Reservation_Uncover
    @Keys               inv.tt_StockKey READONLY,
    @SourceDocumentType varchar(30) = NULL,
    @SourceDocumentId   bigint = NULL,
    @Reason             nvarchar(400) = NULL,
    @UserId             int
AS
BEGIN
    -- SP-25, exceptie: cheile de stoc date apartin firmei apelantului; apelata si din inv.usp_Reservation_Consume.
    -- Rezervarile ramase fara marfa pe cheile date (02.05, S5 3.6; decizia 7): faptul POS care a luat marfa rezervata, lotul rezervat specific
    -- devenit nedisponibil, minusul de inventar. Cantitatea neacoperita trece din rezervat in asteptare, iar rezervarea in Neacoperita, in ordinea
    -- inversa prioritatii (prioritatea cea mai mica, apoi data ceruta cea mai tarzie, apoi cea mai noua):
    --   1. pe randul de sold al lotului: rezervarile specifice peste stocul utilizabil al lotului;
    --   2. pe cheie: toate rezervarile ferme, cat disponibilul e negativ.
    -- Gestiunile si depozitele blocate se sar: rezervarile raman pana la deblocare (decizia 8). Intoarce rezervarile atinse.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Now datetime2(3) = SYSUTCDATETIME();
    DECLARE @K TABLE (WarehouseId int, DepotKey int, ItemVariantId int, PRIMARY KEY (WarehouseId, DepotKey, ItemVariantId));
    INSERT INTO @K
    SELECT k.WarehouseId, k.DepotKey, k.ItemVariantId
    FROM @Keys AS k
    JOIN inv.Warehouse AS w ON w.Id = k.WarehouseId
    LEFT JOIN inv.Depot AS d ON d.Id = NULLIF(k.DepotKey, 0)
    WHERE w.IsBlocked = 0 AND ISNULL(d.IsBlocked, 0) = 0;

    DECLARE @All TABLE (ReservationId bigint PRIMARY KEY, Qty decimal(19,6));
    DECLARE @Pick TABLE (ReservationId bigint PRIMARY KEY, Qty decimal(19,6), IsSpecific bit, WarehouseId int, DepotKey int, ItemVariantId int, LotKey int);
    DECLARE @Step int = 1;

    WHILE @Step <= 2
    BEGIN
        DELETE FROM @Pick;
        IF @Step = 1
        BEGIN
            WITH Deficits AS (
                SELECT s.WarehouseId, s.DepotKey, s.ItemVariantId, s.LotKey,
                    s.ReservedQty - CASE WHEN (s.LotId IS NULL OR (l.Status = 1 AND l.IsTechnical = 0)) AND s.QtyOnHand > 0 THEN s.QtyOnHand ELSE 0 END AS Deficit
                FROM inv.Stock AS s
                JOIN @K AS k ON k.WarehouseId = s.WarehouseId AND k.DepotKey = s.DepotKey AND k.ItemVariantId = s.ItemVariantId
                LEFT JOIN inv.Lot AS l ON l.Id = s.LotId
                WHERE s.ReservedQty > 0
            ),
            Candidates AS (
                SELECT r.Id, x.Deficit, x.WarehouseId, x.DepotKey, x.ItemVariantId, x.LotKey, r.QtyReserved - r.QtyConsumed - r.QtyReleased AS OpenQty,
                    SUM(r.QtyReserved - r.QtyConsumed - r.QtyReleased) OVER (PARTITION BY x.WarehouseId, x.DepotKey, x.ItemVariantId, x.LotKey
                        ORDER BY r.Priority DESC, r.RequiredDate DESC, r.Id DESC ROWS UNBOUNDED PRECEDING) AS Cum
                FROM Deficits AS x
                JOIN inv.Reservation AS r WITH (UPDLOCK, ROWLOCK)
                    ON r.WarehouseId = x.WarehouseId AND r.DepotKey = x.DepotKey AND r.ItemVariantId = x.ItemVariantId AND ISNULL(r.LotId, 0) = x.LotKey
                       AND (r.LotId IS NOT NULL OR r.SerialId IS NOT NULL) AND r.Kind = 1 AND r.Status IN (1, 2, 3, 7)
                       AND r.QtyReserved - r.QtyConsumed - r.QtyReleased > 0
                WHERE x.Deficit > 0
            )
            INSERT INTO @Pick
            SELECT Id, CASE WHEN Deficit - (Cum - OpenQty) >= OpenQty THEN OpenQty ELSE Deficit - (Cum - OpenQty) END, 1, WarehouseId, DepotKey, ItemVariantId, LotKey
            FROM Candidates
            WHERE Deficit - (Cum - OpenQty) > 0;
        END
        ELSE
        BEGIN
            WITH Deficits AS (
                SELECT k.WarehouseId, k.DepotKey, k.ItemVariantId, -a.Available AS Deficit
                FROM @K AS k
                CROSS APPLY inv.ufn_StockKeyAvailability(k.WarehouseId, k.DepotKey, k.ItemVariantId, NULL) AS a
                WHERE a.Available < 0 AND a.SpecificReserved + a.GenericReserved > 0
            ),
            Candidates AS (
                SELECT r.Id, x.Deficit, x.WarehouseId, x.DepotKey, x.ItemVariantId, ISNULL(r.LotId, 0) AS LotKey,
                    CASE WHEN r.LotId IS NOT NULL OR r.SerialId IS NOT NULL THEN 1 ELSE 0 END AS IsSpecific,
                    r.QtyReserved - r.QtyConsumed - r.QtyReleased AS OpenQty,
                    SUM(r.QtyReserved - r.QtyConsumed - r.QtyReleased) OVER (PARTITION BY x.WarehouseId, x.DepotKey, x.ItemVariantId
                        ORDER BY r.Priority DESC, r.RequiredDate DESC, r.Id DESC ROWS UNBOUNDED PRECEDING) AS Cum
                FROM Deficits AS x
                JOIN inv.Reservation AS r WITH (UPDLOCK, ROWLOCK)
                    ON r.WarehouseId = x.WarehouseId AND r.DepotKey = x.DepotKey AND r.ItemVariantId = x.ItemVariantId AND r.Kind = 1
                       AND r.Status IN (1, 2, 3, 7) AND r.QtyReserved - r.QtyConsumed - r.QtyReleased > 0
            )
            INSERT INTO @Pick
            SELECT Id, CASE WHEN Deficit - (Cum - OpenQty) >= OpenQty THEN OpenQty ELSE Deficit - (Cum - OpenQty) END, IsSpecific, WarehouseId, DepotKey,
                ItemVariantId, LotKey
            FROM Candidates
            WHERE Deficit - (Cum - OpenQty) > 0;
        END;

        UPDATE s SET ReservedQty = s.ReservedQty - x.Qty
        FROM inv.Stock AS s
        JOIN (SELECT WarehouseId, DepotKey, ItemVariantId, LotKey, SUM(Qty) AS Qty FROM @Pick WHERE IsSpecific = 1 GROUP BY WarehouseId, DepotKey, ItemVariantId, LotKey) AS x
            ON x.WarehouseId = s.WarehouseId AND x.DepotKey = s.DepotKey AND x.ItemVariantId = s.ItemVariantId AND x.LotKey = s.LotKey;
        UPDATE b SET GenericReservedQty = b.GenericReservedQty - x.Qty, ModifiedAt = @Now
        FROM inv.ReservationBalance AS b
        JOIN (SELECT WarehouseId, DepotKey, ItemVariantId, SUM(Qty) AS Qty FROM @Pick WHERE IsSpecific = 0 GROUP BY WarehouseId, DepotKey, ItemVariantId) AS x
            ON x.WarehouseId = b.WarehouseId AND x.DepotKey = b.DepotKey AND x.ItemVariantId = b.ItemVariantId;
        UPDATE r SET QtyReserved = r.QtyReserved - p.Qty, QtyWaiting = r.QtyWaiting + p.Qty, Status = 7, ModifiedAt = @Now, ModifiedBy = @UserId
        FROM inv.Reservation AS r JOIN @Pick AS p ON p.ReservationId = r.Id;
        INSERT INTO inv.ReservationLog (ReservationId, Action, QtyDelta, QtyReserved, QtyWaiting, QtyConsumed, Status, SourceDocumentType, SourceDocumentId,
            Reason, CreatedBy)
        SELECT r.Id, 7, -p.Qty, r.QtyReserved, r.QtyWaiting, r.QtyConsumed, r.Status, @SourceDocumentType, @SourceDocumentId, @Reason, @UserId
        FROM inv.Reservation AS r JOIN @Pick AS p ON p.ReservationId = r.Id;

        MERGE @All AS t
        USING @Pick AS s ON t.ReservationId = s.ReservationId
        WHEN MATCHED THEN UPDATE SET Qty = t.Qty + s.Qty
        WHEN NOT MATCHED THEN INSERT (ReservationId, Qty) VALUES (s.ReservationId, s.Qty);

        SET @Step += 1;
    END;

    SELECT a.ReservationId, a.Qty AS QtyUncovered, r.SourceModule, r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId, r.WarehouseId, r.ItemVariantId,
        r.LotId, r.QtyReserved - r.QtyConsumed - r.QtyReleased AS QtyReserved, r.QtyWaiting, r.Status
    FROM @All AS a JOIN inv.Reservation AS r ON r.Id = a.ReservationId
    ORDER BY a.ReservationId;
END;
