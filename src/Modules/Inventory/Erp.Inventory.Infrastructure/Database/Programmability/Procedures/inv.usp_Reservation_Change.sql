CREATE OR ALTER PROCEDURE inv.usp_Reservation_Change
    @CompanyId  int,
    @Id         bigint,
    @Action     tinyint,          -- 10 prelungire, 11 prioritate, 6 anulare
    @ExpiresAt  datetime2(0) = NULL,
    @Priority   tinyint = NULL,
    @Reason     nvarchar(400) = NULL,
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Schimbarile interne ale unei rezervari (02.05, S5 3.2, 6): prelungirea (Inv.Reservation.Extend; data noua in viitor, avertizarea se reia),
    -- prioritatea (Inv.Reservation.Priority, 1–9) si anularea (cantitatea blocata se elibereaza; alocarea catre cererile in asteptare o face
    -- apelantul). Doar rezervarile nefinalizate (54557); rezervare inexistenta: 54555; versiune diferita: 54014.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Kind tinyint, @Open decimal(19,6), @Wh int, @Dk int, @Var int, @Lot int, @Serial int, @Version binary(8);
    SELECT @Status = Status, @Kind = Kind, @Open = QtyReserved - QtyConsumed - QtyReleased, @Wh = WarehouseId, @Dk = DepotKey, @Var = ItemVariantId,
        @Lot = LotId, @Serial = SerialId, @Version = RowVersion
    FROM inv.Reservation WITH (UPDLOCK, ROWLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @Status IS NULL
        THROW 54555, N'Rezervarea nu există în firma curentă.', 1;
    IF @Version <> @RowVersion
        THROW 54014, N'Rezervarea a fost modificată de alt utilizator; reîncărcați datele.', 1;
    IF @Status NOT IN (1, 2, 3, 7)
        THROW 54557, N'Rezervarea este livrată, expirată sau anulată; nu se mai poate schimba.', 1;
    IF @Action = 10 AND (@ExpiresAt IS NULL OR @ExpiresAt <= SYSUTCDATETIME())
        THROW 54557, N'Noua dată de expirare trebuie să fie în viitor.', 1;
    IF @Action = 11 AND (@Priority IS NULL OR @Priority NOT BETWEEN 1 AND 9)
        THROW 54557, N'Prioritatea este între 1 și 9.', 1;

    DECLARE @Now datetime2(3) = SYSUTCDATETIME(), @Freed decimal(19,6) = 0;
    IF @Action = 10
        UPDATE inv.Reservation SET ExpiresAt = @ExpiresAt, ExpiryWarnedAt = NULL, ModifiedAt = @Now, ModifiedBy = @UserId WHERE Id = @Id;
    ELSE IF @Action = 11
        UPDATE inv.Reservation SET Priority = @Priority, ModifiedAt = @Now, ModifiedBy = @UserId WHERE Id = @Id;
    ELSE IF @Action = 6
    BEGIN
        IF @Kind = 1 AND @Open > 0
        BEGIN
            IF @Lot IS NULL AND @Serial IS NULL
                UPDATE inv.ReservationBalance SET GenericReservedQty = GenericReservedQty - @Open, ModifiedAt = @Now
                WHERE WarehouseId = @Wh AND DepotKey = @Dk AND ItemVariantId = @Var;
            ELSE
                UPDATE inv.Stock SET ReservedQty = ReservedQty - @Open
                WHERE WarehouseId = @Wh AND DepotKey = @Dk AND ItemVariantId = @Var AND LotKey = ISNULL(@Lot, 0);
            SET @Freed = @Open;
        END;
        UPDATE inv.Reservation SET QtyReleased = QtyReleased + @Open, Status = 6, ModifiedAt = @Now, ModifiedBy = @UserId WHERE Id = @Id;
    END
    ELSE
        THROW 54557, N'Operație necunoscută pentru rezervare.', 1;

    INSERT INTO inv.ReservationLog (ReservationId, Action, QtyDelta, QtyReserved, QtyWaiting, QtyConsumed, Status, Reason, CreatedBy)
    SELECT Id, @Action, -@Freed, QtyReserved, QtyWaiting, QtyConsumed, Status,
        COALESCE(@Reason, CASE @Action WHEN 10 THEN CONCAT(N'Prelungită până la ', CONVERT(nvarchar(16), @ExpiresAt, 120), N' UTC')
                                       WHEN 11 THEN CONCAT(N'Prioritatea ', @Priority) END), @UserId
    FROM inv.Reservation WHERE Id = @Id;

    SELECT r.Id AS ReservationId, r.SourceModule, r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId, r.WarehouseId, r.DepotId, r.ItemVariantId, r.LotId,
        r.SerialId, r.Kind, r.QtyRequested, r.QtyReserved - r.QtyConsumed - r.QtyReleased AS QtyReserved, r.QtyWaiting, r.QtyConsumed, r.Status,
        @Action AS Action, @Freed AS QtyFreed
    FROM inv.Reservation AS r WHERE r.Id = @Id;
END;
