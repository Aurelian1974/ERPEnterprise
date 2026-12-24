CREATE OR ALTER PROCEDURE inv.usp_Reservation_TakeOver
    @CompanyId int,
    @SourceId  bigint,
    @TargetId  bigint,
    @Qty       decimal(19,6),
    @Reason    nvarchar(400),
    @UserId    int
AS
BEGIN
    -- Preluarea unei rezervari (02.05, S5 3.5; decizia 5), cu dreptul Inv.Reservation.Override verificat de apelant: cantitatea trece din
    -- rezervarea ferma sursa in cea destinatie (pentru cat asteapta aceasta); sursa nu se anuleaza, ci trece in asteptare pentru cantitatea
    -- pierduta. Aceeasi cheie (gestiune, depozit, varianta); destinatia generica sau pe acelasi lot. Jurnal in ambele, cu legatura reciproca.
    -- Fara motiv sau de la o rezervare pe serie (protejata: bucata anume a unei comenzi, posibil facturata in avans): 54556; rezervari
    -- inexistente: 54555; stari sau cantitati nepotrivite: 54557.
    -- Cifrele (SP-29): rezervarea (Kind) 1 ferma, (Status) 1 activa, 2 in asteptare, 3 partial livrata, 7 neacoperita; jurnalul (Action) 9 preluare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NULLIF(LTRIM(RTRIM(@Reason)), N'') IS NULL
        THROW 54556, N'Preluarea cere motivul.', 1;
    IF @SourceId = @TargetId OR @Qty <= 0
        THROW 54557, N'Preluarea se face între două rezervări diferite, cu o cantitate pozitivă.', 1;

    DECLARE @S TABLE (Id bigint, Kind tinyint, Status tinyint, WarehouseId int, DepotKey int, ItemVariantId int, LotId int, SerialId int,
        OpenQty decimal(19,6), Waiting decimal(19,6));
    INSERT INTO @S
    SELECT Id, Kind, Status, WarehouseId, DepotKey, ItemVariantId, LotId, SerialId, QtyReserved - QtyConsumed - QtyReleased, QtyWaiting
    FROM inv.Reservation WITH (UPDLOCK, ROWLOCK)
    WHERE Id IN (@SourceId, @TargetId) AND CompanyId = @CompanyId
    ORDER BY Id;

    IF (SELECT COUNT(*) FROM @S) <> 2
        THROW 54555, N'Una dintre rezervări nu există în firma curentă.', 1;
    IF EXISTS (SELECT 1 FROM @S WHERE Id = @SourceId AND SerialId IS NOT NULL)
        THROW 54556, N'Rezervarea pe o serie anume nu se poate prelua.', 1;
    IF EXISTS (SELECT 1 FROM @S WHERE Kind <> 1 OR Status NOT IN (1, 2, 3, 7))
        THROW 54557, N'Preluarea se face doar între rezervări ferme nefinalizate.', 1;
    IF EXISTS (SELECT 1 FROM @S AS s JOIN @S AS t ON t.Id = @TargetId
               WHERE s.Id = @SourceId AND (s.WarehouseId <> t.WarehouseId OR s.DepotKey <> t.DepotKey OR s.ItemVariantId <> t.ItemVariantId
                                           OR (t.LotId IS NOT NULL AND ISNULL(s.LotId, 0) <> t.LotId) OR t.SerialId IS NOT NULL))
        THROW 54557, N'Rezervările trebuie să fie pe aceeași gestiune și articol; destinația, generică sau pe același lot.', 1;

    DECLARE @Message nvarchar(2048);
    SELECT @Message = core.fn_ThrowMessage(CASE WHEN s.OpenQty < @Qty THEN CONCAT(N'Rezervarea sursă are doar ', FORMAT(s.OpenQty, N'0.######', 'ro-RO'), N' blocate.')
                           WHEN t.Waiting < @Qty THEN CONCAT(N'Rezervarea destinație așteaptă doar ', FORMAT(t.Waiting, N'0.######', 'ro-RO'), N'.') END)
    FROM @S AS s JOIN @S AS t ON t.Id = @TargetId
    WHERE s.Id = @SourceId;
    IF @Message IS NOT NULL
        THROW 54557, @Message, 1;

    -- Rezervatul pe cheie ramane acelasi; se muta doar intre specific (randul lotului) si generic, cand sursa e pe lot si destinatia generica.
    DECLARE @Now datetime2(3) = SYSUTCDATETIME(), @SourceLot int = (SELECT LotId FROM @S WHERE Id = @SourceId),
        @TargetLot int = (SELECT LotId FROM @S WHERE Id = @TargetId), @Wh int, @Dk int, @Var int;
    SELECT @Wh = WarehouseId, @Dk = DepotKey, @Var = ItemVariantId FROM @S WHERE Id = @SourceId;
    IF @SourceLot IS NOT NULL AND @TargetLot IS NULL
    BEGIN
        UPDATE inv.Stock SET ReservedQty = ReservedQty - @Qty
        WHERE WarehouseId = @Wh AND DepotKey = @Dk AND ItemVariantId = @Var AND LotKey = @SourceLot;
        IF NOT EXISTS (SELECT 1 FROM inv.ReservationBalance WITH (UPDLOCK, HOLDLOCK) WHERE WarehouseId = @Wh AND DepotKey = @Dk AND ItemVariantId = @Var)
            INSERT INTO inv.ReservationBalance (WarehouseId, DepotId, ItemVariantId) VALUES (@Wh, NULLIF(@Dk, 0), @Var);
        UPDATE inv.ReservationBalance SET GenericReservedQty = GenericReservedQty + @Qty, ModifiedAt = @Now
        WHERE WarehouseId = @Wh AND DepotKey = @Dk AND ItemVariantId = @Var;
    END;

    UPDATE inv.Reservation SET QtyReserved = QtyReserved - @Qty, QtyWaiting = QtyWaiting + @Qty, Status = 2, ModifiedAt = @Now, ModifiedBy = @UserId
    WHERE Id = @SourceId;
    UPDATE inv.Reservation
    SET QtyReserved = QtyReserved + @Qty, QtyWaiting = QtyWaiting - @Qty,
        Status = CASE WHEN QtyWaiting - @Qty > 0 THEN Status WHEN QtyConsumed > 0 THEN 3 ELSE 1 END, ModifiedAt = @Now, ModifiedBy = @UserId
    WHERE Id = @TargetId;

    INSERT INTO inv.ReservationLog (ReservationId, Action, QtyDelta, QtyReserved, QtyWaiting, QtyConsumed, Status, RelatedReservationId, Reason, CreatedBy)
    SELECT r.Id, 9, CASE WHEN r.Id = @SourceId THEN -@Qty ELSE @Qty END, r.QtyReserved, r.QtyWaiting, r.QtyConsumed, r.Status,
        CASE WHEN r.Id = @SourceId THEN @TargetId ELSE @SourceId END, @Reason, @UserId
    FROM inv.Reservation AS r WHERE r.Id IN (@SourceId, @TargetId);

    SELECT r.Id AS ReservationId, r.SourceModule, r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId, r.WarehouseId, r.DepotId, r.ItemVariantId, r.LotId,
        r.SerialId, r.Kind, r.QtyRequested, r.QtyReserved - r.QtyConsumed - r.QtyReleased AS QtyReserved, r.QtyWaiting, r.QtyConsumed, r.Status,
        CAST(9 AS tinyint) AS Action, CAST(0 AS decimal(19,6)) AS QtyFreed
    FROM inv.Reservation AS r WHERE r.Id IN (@SourceId, @TargetId)
    ORDER BY CASE WHEN r.Id = @SourceId THEN 0 ELSE 1 END;

    SELECT DisplayName FROM core.[User] WHERE Id = @UserId;
END;
