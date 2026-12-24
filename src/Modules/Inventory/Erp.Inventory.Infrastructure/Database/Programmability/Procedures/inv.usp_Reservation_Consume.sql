CREATE OR ALTER PROCEDURE inv.usp_Reservation_Consume
    @CompanyId          int,
    @SourceModule       varchar(20),
    @SourceDocumentType varchar(30),
    @SourceDocumentId   bigint,
    @IsExternalFact     bit = 0,
    @Moves              inv.tt_ReservationMove READONLY,
    @UserId             int
AS
BEGIN
    -- Rezervarile dupa inregistrarea unui set de miscari (02.05, S5 2 regula 2, 3.2, 3.6; din IStockLedger.PostAsync), in tranzactia apelantului,
    -- cu randurile de sold deja blocate de inregistrare:
    --   1. consumul: iesirea liniei care consuma rezervarea (ConsumesSourceLineId, aceeasi cheie) scade rezervarea ferma a liniei; ce depaseste
    --      rezervarea acopera intai cantitatea in asteptare a liniei, din disponibil;
    --   2. o iesire nu poate lua marfa rezervata pentru alta linie: dupa consum, o cheie cu iesire peste rezervarea proprie si cu rezervari ramase
    --      nu poate avea disponibilul negativ; un lot rezervat specific si o serie rezervata nu pot fi luate de alta linie (54552);
    --   3. faptele din afara ERP (POS) se accepta mereu: rezervarile ramase fara acoperire trec in Neacoperita (cantitatea trece in asteptare), in
    --      ordinea inversa prioritatii, intai pe lot, apoi pe cheie (decizia 7). Intoarce rezervarile devenite Neacoperite.
    -- Cifrele (SP-29): rezervarea (Kind) 1 ferma, (Status) 1 activa, 2 in asteptare, 3 partial livrata, 4 livrata, 7 neacoperita; jurnalul (Action) 3 consum;
    -- lotul (Lot.Status) 1 disponibil.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Now datetime2(3) = SYSUTCDATETIME();

    -- 1. Consumul.
    DECLARE @Consumed TABLE (ReservationId bigint PRIMARY KEY, WarehouseId int, DepotKey int, ItemVariantId int, LotKey int, IsSpecific bit,
        Issued decimal(19,6), FromOpen decimal(19,6), FromWaiting decimal(19,6));
    INSERT INTO @Consumed (ReservationId, WarehouseId, DepotKey, ItemVariantId, LotKey, IsSpecific, Issued)
    SELECT r.Id, r.WarehouseId, r.DepotKey, r.ItemVariantId, ISNULL(r.LotId, 0),
        CASE WHEN r.LotId IS NOT NULL OR r.SerialId IS NOT NULL THEN 1 ELSE 0 END, m.Issued
    FROM (SELECT ConsumesSourceLineId, WarehouseId, ISNULL(DepotId, 0) AS DepotKey, ItemVariantId, SUM(-QtyBase) AS Issued
          FROM @Moves WHERE ConsumesSourceLineId IS NOT NULL AND QtyBase < 0 AND IsReversal = 0
          GROUP BY ConsumesSourceLineId, WarehouseId, ISNULL(DepotId, 0), ItemVariantId) AS m
    JOIN inv.Reservation AS r WITH (UPDLOCK, ROWLOCK)
        ON r.SourceModule = @SourceModule AND r.SourceLineId = m.ConsumesSourceLineId AND r.Kind = 1 AND r.Status IN (1, 2, 3, 7)
           AND r.CompanyId = @CompanyId AND r.WarehouseId = m.WarehouseId AND r.DepotKey = m.DepotKey AND r.ItemVariantId = m.ItemVariantId;

    UPDATE c
    SET FromOpen = CASE WHEN c.Issued < o.OpenQty THEN c.Issued ELSE o.OpenQty END,
        FromWaiting = CASE WHEN c.Issued - o.OpenQty <= 0 THEN 0 WHEN c.Issued - o.OpenQty < r.QtyWaiting THEN c.Issued - o.OpenQty ELSE r.QtyWaiting END
    FROM @Consumed AS c
    JOIN inv.Reservation AS r ON r.Id = c.ReservationId
    CROSS APPLY (SELECT r.QtyReserved - r.QtyConsumed - r.QtyReleased AS OpenQty) AS o;

    UPDATE s SET ReservedQty = s.ReservedQty - x.Qty
    FROM inv.Stock AS s
    JOIN (SELECT WarehouseId, DepotKey, ItemVariantId, LotKey, SUM(FromOpen) AS Qty FROM @Consumed WHERE IsSpecific = 1 AND FromOpen > 0
          GROUP BY WarehouseId, DepotKey, ItemVariantId, LotKey) AS x
        ON x.WarehouseId = s.WarehouseId AND x.DepotKey = s.DepotKey AND x.ItemVariantId = s.ItemVariantId AND x.LotKey = s.LotKey;
    UPDATE b SET GenericReservedQty = b.GenericReservedQty - x.Qty, ModifiedAt = @Now
    FROM inv.ReservationBalance AS b
    JOIN (SELECT WarehouseId, DepotKey, ItemVariantId, SUM(FromOpen) AS Qty FROM @Consumed WHERE IsSpecific = 0 AND FromOpen > 0
          GROUP BY WarehouseId, DepotKey, ItemVariantId) AS x
        ON x.WarehouseId = b.WarehouseId AND x.DepotKey = b.DepotKey AND x.ItemVariantId = b.ItemVariantId;

    UPDATE r
    SET QtyReserved = r.QtyReserved + c.FromWaiting, QtyWaiting = r.QtyWaiting - c.FromWaiting, QtyConsumed = r.QtyConsumed + c.FromOpen + c.FromWaiting,
        Status = CASE WHEN r.QtyWaiting - c.FromWaiting > 0 THEN 2
                      WHEN r.QtyReserved - r.QtyConsumed - r.QtyReleased - c.FromOpen = 0 THEN 4 ELSE 3 END,
        ModifiedAt = @Now, ModifiedBy = @UserId
    FROM inv.Reservation AS r JOIN @Consumed AS c ON c.ReservationId = r.Id
    WHERE c.FromOpen + c.FromWaiting > 0;

    INSERT INTO inv.ReservationLog (ReservationId, Action, QtyDelta, QtyReserved, QtyWaiting, QtyConsumed, Status, SourceDocumentType, SourceDocumentId, CreatedBy)
    SELECT r.Id, 3, -c.FromOpen, r.QtyReserved, r.QtyWaiting, r.QtyConsumed, r.Status, @SourceDocumentType, @SourceDocumentId, @UserId
    FROM inv.Reservation AS r JOIN @Consumed AS c ON c.ReservationId = r.Id
    WHERE c.FromOpen + c.FromWaiting > 0;

    -- Cheile cu iesiri, cu cantitatea iesita din randurile utilizabile (loturile disponibile) si cea luata din rezervarile proprii.
    DECLARE @Keys TABLE (WarehouseId int, DepotKey int, ItemVariantId int, Excess decimal(19,6), PRIMARY KEY (WarehouseId, DepotKey, ItemVariantId));
    INSERT INTO @Keys
    SELECT m.WarehouseId, ISNULL(m.DepotId, 0), m.ItemVariantId,
        SUM(CASE WHEN m.LotId IS NULL OR (l.Status = 1 AND l.IsTechnical = 0) THEN -m.QtyBase ELSE 0 END)
        - ISNULL((SELECT SUM(c.FromOpen) FROM @Consumed AS c WHERE c.WarehouseId = m.WarehouseId AND c.DepotKey = ISNULL(m.DepotId, 0)
                  AND c.ItemVariantId = m.ItemVariantId), 0)
    FROM @Moves AS m
    LEFT JOIN inv.Lot AS l ON l.Id = m.LotId
    GROUP BY m.WarehouseId, ISNULL(m.DepotId, 0), m.ItemVariantId
    HAVING MIN(m.QtyBase) < 0;

    IF @IsExternalFact = 0
    BEGIN
        -- 2. Marfa rezervata pentru alta linie.
        DECLARE @Message nvarchar(2048);
        SELECT TOP (1) @Message = CONCAT(N'Marfa este rezervată pentru alte comenzi: ', v.Code, N' în gestiunea ', w.Code, N' are disponibil ',
            FORMAT(a.Available + k.Excess, N'0.######', 'ro-RO'), N'; ieșirea cere ', FORMAT(k.Excess, N'0.######', 'ro-RO'), N' peste rezervarea proprie.')
        FROM @Keys AS k
        CROSS APPLY inv.ufn_StockKeyAvailability(k.WarehouseId, k.DepotKey, k.ItemVariantId, NULL) AS a
        JOIN core.ItemVariant AS v ON v.Id = k.ItemVariantId
        JOIN inv.Warehouse AS w ON w.Id = k.WarehouseId
        WHERE k.Excess > 0 AND a.Available < 0 AND a.SpecificReserved + a.GenericReserved > 0;
        IF @Message IS NULL
            SELECT TOP (1) @Message = CONCAT(N'Lotul ', l.LotCode, N' al articolului ', v.Code, N' este rezervat pentru altă comandă.')
            FROM (SELECT DISTINCT WarehouseId, ISNULL(DepotId, 0) AS DepotKey, ItemVariantId, LotId FROM @Moves WHERE QtyBase < 0 AND LotId IS NOT NULL) AS m
            JOIN inv.Stock AS s ON s.WarehouseId = m.WarehouseId AND s.DepotKey = m.DepotKey AND s.ItemVariantId = m.ItemVariantId AND s.LotKey = m.LotId
            JOIN inv.Lot AS l ON l.Id = m.LotId
            JOIN core.ItemVariant AS v ON v.Id = m.ItemVariantId
            WHERE s.ReservedQty > 0 AND s.QtyOnHand < s.ReservedQty;
        IF @Message IS NULL
            SELECT TOP (1) @Message = CONCAT(N'Seria ', s.SerialNo, N' este rezervată pentru altă comandă.')
            FROM @Moves AS m
            JOIN inv.Reservation AS r ON r.SerialId = m.SerialId AND r.Kind = 1 AND r.Status IN (1, 2, 3, 7) AND r.QtyReserved - r.QtyConsumed - r.QtyReleased > 0
            JOIN inv.Serial AS s ON s.Id = m.SerialId
            WHERE m.QtyBase < 0 AND m.SerialId IS NOT NULL;
        IF @Message IS NOT NULL
        BEGIN
            SET @Message = core.fn_ThrowMessage(@Message);
            THROW 54552, @Message, 1;
        END;
    END
    ELSE
    BEGIN
        -- 3. Faptul din afara ERP: rezervarile ramase fara marfa pe cheile cu iesiri devin Neacoperite.
        DECLARE @Touched inv.tt_StockKey;
        INSERT INTO @Touched SELECT DISTINCT WarehouseId, ISNULL(DepotId, 0), ItemVariantId FROM @Moves WHERE QtyBase < 0;
        EXEC inv.usp_Reservation_Uncover @Keys = @Touched, @SourceDocumentType = @SourceDocumentType, @SourceDocumentId = @SourceDocumentId,
            @Reason = N'Vânzare din afara ERP (POS) din marfa rezervată.', @UserId = @UserId;
        RETURN;
    END;

    SELECT CAST(NULL AS bigint) AS ReservationId, CAST(0 AS decimal(19,6)) AS QtyUncovered, CAST(NULL AS varchar(20)) AS SourceModule,
        CAST(NULL AS varchar(20)) AS SourceDocumentType, CAST(0 AS bigint) AS SourceDocumentId, CAST(0 AS bigint) AS SourceLineId, 0 AS WarehouseId,
        0 AS ItemVariantId, CAST(NULL AS int) AS LotId, CAST(0 AS decimal(19,6)) AS QtyReserved, CAST(0 AS decimal(19,6)) AS QtyWaiting, CAST(0 AS tinyint) AS Status
    WHERE 1 = 0;
END;