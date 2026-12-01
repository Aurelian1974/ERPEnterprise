CREATE OR ALTER PROCEDURE inv.usp_Reservation_AllocateWaiting
    @CompanyId     int,
    @Keys          inv.tt_StockKey READONLY,
    @WarehouseId   int = NULL,
    @ReservationId bigint = NULL,
    @Manual        bit = 0,
    @TriggerType   varchar(30) = NULL,
    @TriggerId     bigint = NULL,
    @Reason        nvarchar(400) = NULL,
    @UserId        int
AS
BEGIN
    -- Alocarea cererilor in asteptare (02.05, S5 3.3; decizia 4), in tranzactia intrarii care a crescut disponibilul: receptia, transferul
    -- primit, eliberarea lotului, deblocarea gestiunii, eliberarea sau expirarea altei rezervari. Pe cheile date (sau pe toate cheile cu cereri
    -- in asteptare ale gestiunii @WarehouseId), rezervarile ferme cu cantitate in asteptare primesc disponibilul, in ordinea prioritatii (1 e cea
    -- mai mare), a datei cerute si a datei cererii. Rezervarea generica a unui client cu durata minima ia doar din loturile eligibile; cea
    -- specifica doar din lotul ei. Cu StockSettings.AutoAllocateWaiting = 0, alocarea se face doar manual (@Manual = 1). Gestiunile si depozitele
    -- blocate se sar (decizia 8). Intoarce alocarile, pentru RezervareAlocata.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Allocated TABLE (ReservationId bigint PRIMARY KEY, QtyAllocated decimal(19,6));

    IF @Manual = 0 AND ISNULL((SELECT AutoAllocateWaiting FROM inv.StockSettings WHERE CompanyId = @CompanyId), 1) = 0
    BEGIN
        SELECT CAST(0 AS bigint) AS ReservationId, CAST(NULL AS varchar(20)) AS SourceModule, CAST(NULL AS varchar(20)) AS SourceDocumentType,
            CAST(0 AS bigint) AS SourceDocumentId, CAST(0 AS bigint) AS SourceLineId, 0 AS WarehouseId, CAST(NULL AS int) AS DepotId, 0 AS ItemVariantId,
            CAST(NULL AS int) AS LotId, CAST(0 AS decimal(19,6)) AS QtyAllocated, CAST(0 AS decimal(19,6)) AS QtyReserved, CAST(0 AS decimal(19,6)) AS QtyWaiting,
            CAST(0 AS tinyint) AS Status
        WHERE 1 = 0;
        RETURN;
    END;

    DECLARE @K TABLE (WarehouseId int, DepotKey int, ItemVariantId int, PRIMARY KEY (WarehouseId, DepotKey, ItemVariantId));
    INSERT INTO @K
    SELECT x.WarehouseId, x.DepotKey, x.ItemVariantId
    FROM (SELECT WarehouseId, DepotKey, ItemVariantId FROM @Keys
          UNION
          SELECT r.WarehouseId, r.DepotKey, r.ItemVariantId FROM inv.Reservation AS r
          WHERE (r.WarehouseId = @WarehouseId OR r.Id = @ReservationId) AND r.CompanyId = @CompanyId AND r.Kind = 1 AND r.Status IN (2, 7) AND r.QtyWaiting > 0) AS x
    JOIN inv.Warehouse AS w ON w.Id = x.WarehouseId AND w.CompanyId = @CompanyId
    LEFT JOIN inv.Depot AS d ON d.Id = NULLIF(x.DepotKey, 0)
    WHERE w.IsBlocked = 0 AND ISNULL(d.IsBlocked, 0) = 0;

    -- Cererile in asteptare, in ordinea alocarii.
    DECLARE @Queue TABLE (RowNo int IDENTITY(1,1) PRIMARY KEY, ReservationId bigint, WarehouseId int, DepotKey int, ItemVariantId int, LotId int, SerialId int,
        PartnerId int, RequiredDate date);
    INSERT INTO @Queue (ReservationId, WarehouseId, DepotKey, ItemVariantId, LotId, SerialId, PartnerId, RequiredDate)
    SELECT r.Id, r.WarehouseId, r.DepotKey, r.ItemVariantId, r.LotId, r.SerialId, r.PartnerId, r.RequiredDate
    FROM inv.Reservation AS r
    JOIN @K AS k ON k.WarehouseId = r.WarehouseId AND k.DepotKey = r.DepotKey AND k.ItemVariantId = r.ItemVariantId
    WHERE r.CompanyId = @CompanyId AND r.Kind = 1 AND r.Status IN (2, 7) AND r.QtyWaiting > 0 AND (@ReservationId IS NULL OR r.Id = @ReservationId)
    ORDER BY r.Priority, r.RequiredDate, r.CreatedAt, r.Id;

    IF NOT EXISTS (SELECT 1 FROM @Queue)
    BEGIN
        SELECT CAST(0 AS bigint) AS ReservationId, CAST(NULL AS varchar(20)) AS SourceModule, CAST(NULL AS varchar(20)) AS SourceDocumentType,
            CAST(0 AS bigint) AS SourceDocumentId, CAST(0 AS bigint) AS SourceLineId, 0 AS WarehouseId, CAST(NULL AS int) AS DepotId, 0 AS ItemVariantId,
            CAST(NULL AS int) AS LotId, CAST(0 AS decimal(19,6)) AS QtyAllocated, CAST(0 AS decimal(19,6)) AS QtyReserved, CAST(0 AS decimal(19,6)) AS QtyWaiting,
            CAST(0 AS tinyint) AS Status
        WHERE 1 = 0;
        RETURN;
    END;

    -- Blocarea cheilor: randurile de sold (in ordinea cheii, ca la inregistrarea miscarilor), apoi rezervatul generic si rezervarile.
    DECLARE @Locked TABLE (Id bigint PRIMARY KEY);
    INSERT INTO @Locked
    SELECT s.Id FROM inv.Stock AS s WITH (UPDLOCK, HOLDLOCK, ROWLOCK)
    JOIN @K AS k ON k.WarehouseId = s.WarehouseId AND k.DepotKey = s.DepotKey AND k.ItemVariantId = s.ItemVariantId
    ORDER BY s.WarehouseId, s.DepotKey, s.ItemVariantId, s.LotKey;
    INSERT INTO inv.ReservationBalance (WarehouseId, DepotId, ItemVariantId)
    SELECT k.WarehouseId, NULLIF(k.DepotKey, 0), k.ItemVariantId
    FROM @K AS k
    WHERE NOT EXISTS (SELECT 1 FROM inv.ReservationBalance AS b WITH (UPDLOCK, HOLDLOCK)
                      WHERE b.WarehouseId = k.WarehouseId AND b.DepotKey = k.DepotKey AND b.ItemVariantId = k.ItemVariantId);
    DELETE FROM @Locked;
    INSERT INTO @Locked
    SELECT r.Id FROM inv.Reservation AS r WITH (UPDLOCK, ROWLOCK) JOIN @Queue AS q ON q.ReservationId = r.Id;

    DECLARE @Now datetime2(3) = SYSUTCDATETIME();
    DECLARE @Row int = 1, @Last int = (SELECT MAX(RowNo) FROM @Queue);
    DECLARE @Id bigint, @Wh int, @Dk int, @Var int, @Lot int, @Serial int, @Partner int, @Required date, @MinExpiry date, @Cap decimal(19,6),
        @Waiting decimal(19,6), @Qty decimal(19,6);

    WHILE @Row <= @Last
    BEGIN
        SELECT @Id = ReservationId, @Wh = WarehouseId, @Dk = DepotKey, @Var = ItemVariantId, @Lot = LotId, @Serial = SerialId, @Partner = PartnerId,
            @Required = RequiredDate
        FROM @Queue WHERE RowNo = @Row;
        SET @Waiting = (SELECT QtyWaiting FROM inv.Reservation WHERE Id = @Id AND Status IN (2, 7));
        SET @MinExpiry = (SELECT MinExpiryDate FROM inv.ufn_ReservationMinExpiry(@CompanyId, @Var, @Partner, @Required));

        SELECT @Cap = CASE WHEN a.Available <= 0 THEN 0
                           WHEN @Lot IS NULL AND @Serial IS NULL AND @MinExpiry IS NOT NULL AND a.EligibleFree - a.GenericReserved < a.Available
                               THEN CASE WHEN a.EligibleFree - a.GenericReserved > 0 THEN a.EligibleFree - a.GenericReserved ELSE 0 END
                           ELSE a.Available END
        FROM inv.ufn_StockKeyAvailability(@Wh, @Dk, @Var, @MinExpiry) AS a;

        IF @Lot IS NOT NULL OR @Serial IS NOT NULL
        BEGIN
            DECLARE @LotFree decimal(19,6) = ISNULL((SELECT s.QtyOnHand - s.ReservedQty FROM inv.Stock AS s JOIN inv.Lot AS l ON l.Id = s.LotId
                                                     WHERE s.WarehouseId = @Wh AND s.DepotKey = @Dk AND s.ItemVariantId = @Var AND s.LotKey = ISNULL(@Lot, 0)
                                                       AND l.Status = 1 AND l.IsTechnical = 0), 0);
            IF @Lot IS NULL
                SET @LotFree = ISNULL((SELECT s.QtyOnHand - s.ReservedQty FROM inv.Stock AS s
                                       WHERE s.WarehouseId = @Wh AND s.DepotKey = @Dk AND s.ItemVariantId = @Var AND s.LotKey = 0), 0);
            IF @Serial IS NOT NULL AND NOT EXISTS (SELECT 1 FROM inv.Serial WHERE Id = @Serial AND Status = 1 AND WarehouseId = @Wh AND ISNULL(DepotId, 0) = @Dk)
                SET @LotFree = 0;
            IF @LotFree < @Cap
                SET @Cap = CASE WHEN @LotFree > 0 THEN @LotFree ELSE 0 END;
        END;

        SET @Qty = CASE WHEN ISNULL(@Waiting, 0) < ISNULL(@Cap, 0) THEN ISNULL(@Waiting, 0) ELSE ISNULL(@Cap, 0) END;
        IF @Qty > 0
        BEGIN
            IF @Lot IS NULL AND @Serial IS NULL
                UPDATE inv.ReservationBalance SET GenericReservedQty = GenericReservedQty + @Qty, ModifiedAt = @Now
                WHERE WarehouseId = @Wh AND DepotKey = @Dk AND ItemVariantId = @Var;
            ELSE
                UPDATE inv.Stock SET ReservedQty = ReservedQty + @Qty
                WHERE WarehouseId = @Wh AND DepotKey = @Dk AND ItemVariantId = @Var AND LotKey = ISNULL(@Lot, 0);

            UPDATE inv.Reservation
            SET QtyReserved = QtyReserved + @Qty, QtyWaiting = QtyWaiting - @Qty,
                Status = CASE WHEN QtyWaiting - @Qty > 0 THEN Status WHEN QtyConsumed > 0 THEN 3 ELSE 1 END, ModifiedAt = @Now, ModifiedBy = @UserId
            WHERE Id = @Id;
            INSERT INTO inv.ReservationLog (ReservationId, Action, QtyDelta, QtyReserved, QtyWaiting, QtyConsumed, Status, SourceDocumentType, SourceDocumentId,
                Reason, CreatedBy)
            SELECT Id, 8, @Qty, QtyReserved, QtyWaiting, QtyConsumed, Status, @TriggerType, @TriggerId, @Reason, @UserId
            FROM inv.Reservation WHERE Id = @Id;
            INSERT INTO @Allocated VALUES (@Id, @Qty);
        END;

        SET @Row += 1;
    END;

    SELECT r.Id AS ReservationId, r.SourceModule, r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId, r.WarehouseId, r.DepotId, r.ItemVariantId, r.LotId,
        a.QtyAllocated, r.QtyReserved - r.QtyConsumed - r.QtyReleased AS QtyReserved, r.QtyWaiting, r.Status
    FROM @Allocated AS a JOIN inv.Reservation AS r ON r.Id = a.ReservationId
    ORDER BY r.Priority, r.RequiredDate, r.CreatedAt, r.Id;
END;
