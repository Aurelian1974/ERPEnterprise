CREATE OR ALTER PROCEDURE inv.usp_Reservation_Upsert
    @CompanyId          int,
    @SourceModule       varchar(20),
    @SourceDocumentType varchar(20),
    @SourceDocumentId   bigint,
    @SourceLineId       bigint,
    @DepotId            int = NULL,
    @WarehouseId        int,
    @ItemVariantId      int,
    @LotId              int = NULL,
    @SerialId           int = NULL,
    @QtyBase            decimal(19,6),
    @Kind               tinyint,
    @PartnerId          int = NULL,
    @RequiredDate       date,
    @Priority           tinyint = NULL,
    @ExpiresAt          datetime2(0) = NULL,
    @AllowWaiting       bit = 1,
    @Reason             nvarchar(400) = NULL,
    @UserId             int
AS
BEGIN
    -- Rezervarea unei linii (02.05, S5 3.2, 3.3; IStockLedger.ReserveAsync), in tranzactia apelantului: creeaza rezervarea sau o ajusteaza la
    -- cantitatea noua a liniei (@QtyBase = cantitatea totala a liniei, in UM de baza). Rezervarea ferma blocheaza cat e disponibil (randurile de
    -- sold ale cheii si randul de rezervat generic blocate cu UPDLOCK, SP-11, ca doua rezervari simultane sa nu ia aceeasi marfa); restul ramane in
    -- asteptare (decizia 4) sau, fara @AllowWaiting, e refuzat (54551). Rezervarea provizorie nu blocheaza nimic (decizia 1). Rezervarea generica
    -- (fara lot si serie) se tine in inv.ReservationBalance; cea specifica pe randul de sold al lotului (inv.Stock.ReservedQty). Schimbarea cheii
    -- anuleaza rezervarea veche si creeaza una noua. Coduri: 54551, 54553, 54554, 54558, 54105.
    -- Cifrele (SP-29): rezervarea (Kind) 1 ferma, 2 provizorie, (Status) 1 activa, 2 in asteptare, 3 partial livrata, 4 livrata, 6 anulata, 7 neacoperita;
    -- jurnalul (Action) 1 creare, 2 ajustare, 6 anulare; gestiunea (Kind) 3 tranzit, 4 custodie, (Purpose) 1 obisnuita; lotul (Status) 1 disponibil; seria (Status) 1 in stoc.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @SerialId IS NOT NULL AND @QtyBase <> 1
        THROW 54558, N'Rezervarea pe serie are cantitatea 1.', 1;
    IF @QtyBase <= 0 OR @Kind NOT IN (1, 2)
        THROW 54104, N'Cantitatea rezervării trebuie să fie pozitivă.', 1;

    IF NOT EXISTS (SELECT 1 FROM inv.Warehouse WHERE Id = @WarehouseId AND CompanyId = @CompanyId AND IsActive = 1 AND Kind NOT IN (3, 4) AND Purpose = 1)
       OR (@DepotId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM inv.DepotWarehouse AS dw JOIN inv.Depot AS d ON d.Id = dw.DepotId
                                                WHERE dw.DepotId = @DepotId AND dw.WarehouseId = @WarehouseId AND d.CompanyId = @CompanyId))
        THROW 54553, N'Gestiunea nu primește rezervări (tranzit, custodie, retur, ambalaje SGR, inactivă sau din altă firmă).', 1;
    IF NOT EXISTS (SELECT 1 FROM core.ItemVariant AS v JOIN core.Item AS i ON i.Id = v.ItemId WHERE v.Id = @ItemVariantId AND v.IsActive = 1 AND i.IsStockable = 1)
        THROW 54105, N'Varianta este inactivă sau articolul nu este stocabil.', 1;

    -- Rezervarea specifica: seria (in stoc in gestiune, cu lotul ei) sau lotul (al variantei, in starea Disponibil, nu tehnic).
    IF @SerialId IS NOT NULL
    BEGIN
        DECLARE @SerialLotId int, @SerialOk bit = 0;
        SELECT @SerialLotId = s.LotId, @SerialOk = CASE WHEN s.Status = 1 AND s.WarehouseId = @WarehouseId AND ISNULL(s.DepotId, 0) = ISNULL(@DepotId, 0) THEN 1 ELSE 0 END
        FROM inv.Serial AS s WHERE s.Id = @SerialId AND s.CompanyId = @CompanyId AND s.ItemVariantId = @ItemVariantId;
        IF @SerialOk = 0 OR (@LotId IS NOT NULL AND ISNULL(@SerialLotId, 0) <> @LotId)
            THROW 54554, N'Seria nu este în stoc în gestiunea cerută.', 1;
        SET @LotId = @SerialLotId;
    END;
    IF @LotId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM inv.Lot WHERE Id = @LotId AND CompanyId = @CompanyId AND ItemVariantId = @ItemVariantId
                                                                    AND Status = 1 AND IsTechnical = 0)
        THROW 54554, N'Lotul cerut nu este disponibil (carantină, blocat, expirat, retras sau al altei variante).', 1;

    -- Durata minima ramasa ceruta de client (S5 regula 4): rezervarea generica numara doar loturile eligibile; cea specifica cere un lot eligibil.
    DECLARE @MinExpiry date = (SELECT MinExpiryDate FROM inv.ufn_ReservationMinExpiry(@CompanyId, @ItemVariantId, @PartnerId, @RequiredDate));
    IF @Kind = 1 AND @LotId IS NOT NULL AND @MinExpiry IS NOT NULL
       AND EXISTS (SELECT 1 FROM inv.Lot WHERE Id = @LotId AND ExpiryDate IS NOT NULL AND ExpiryDate < @MinExpiry)
        THROW 54554, N'Lotul cerut are prea puține zile până la expirare pentru acest client.', 1;

    DECLARE @DepotKey int = ISNULL(@DepotId, 0);
    DECLARE @IsSpecific bit = CASE WHEN @LotId IS NOT NULL OR @SerialId IS NOT NULL THEN 1 ELSE 0 END;
    DECLARE @Now datetime2(3) = SYSUTCDATETIME();

    -- Blocarea cheii: randurile de sold (in ordinea lotului, ca la inregistrarea miscarilor), apoi randul de rezervat generic.
    DECLARE @Locked TABLE (StockId bigint PRIMARY KEY);
    INSERT INTO @Locked
    SELECT s.Id FROM inv.Stock AS s WITH (UPDLOCK, HOLDLOCK, ROWLOCK)
    WHERE s.WarehouseId = @WarehouseId AND s.DepotKey = @DepotKey AND s.ItemVariantId = @ItemVariantId
    ORDER BY s.LotKey;
    IF NOT EXISTS (SELECT 1 FROM inv.ReservationBalance WITH (UPDLOCK, HOLDLOCK)
                   WHERE WarehouseId = @WarehouseId AND DepotKey = @DepotKey AND ItemVariantId = @ItemVariantId)
        INSERT INTO inv.ReservationBalance (WarehouseId, DepotId, ItemVariantId) VALUES (@WarehouseId, @DepotId, @ItemVariantId);

    -- Rezervarea existenta a liniei (de acelasi fel).
    DECLARE @Id bigint, @OldWarehouseId int, @OldDepotKey int, @OldVariantId int, @OldLotId int, @OldSerialId int, @Reserved decimal(19,6),
        @Waiting decimal(19,6), @Consumed decimal(19,6), @Released decimal(19,6), @OldStatus tinyint;
    SELECT @Id = Id, @OldWarehouseId = WarehouseId, @OldDepotKey = DepotKey, @OldVariantId = ItemVariantId, @OldLotId = LotId, @OldSerialId = SerialId,
        @Reserved = QtyReserved, @Waiting = QtyWaiting, @Consumed = QtyConsumed, @Released = QtyReleased, @OldStatus = Status
    FROM inv.Reservation WITH (UPDLOCK, ROWLOCK)
    WHERE SourceModule = @SourceModule AND SourceLineId = @SourceLineId AND Kind = @Kind AND Status IN (1, 2, 3, 7) AND CompanyId = @CompanyId;
    IF @Id IS NULL
        SELECT @Reserved = 0, @Waiting = 0, @Consumed = 0, @Released = 0;

    DECLARE @Changes TABLE (ReservationId bigint, Action tinyint, QtyFreed decimal(19,6) NOT NULL DEFAULT (0));

    -- Cheia s-a schimbat (alta gestiune, varianta, lot sau serie): rezervarea veche se anuleaza.
    IF @Id IS NOT NULL AND (@OldWarehouseId <> @WarehouseId OR @OldDepotKey <> @DepotKey OR @OldVariantId <> @ItemVariantId
                            OR ISNULL(@OldLotId, 0) <> ISNULL(@LotId, 0) OR ISNULL(@OldSerialId, 0) <> ISNULL(@SerialId, 0))
    BEGIN
        DECLARE @OldOpen decimal(19,6) = @Reserved - @Consumed - @Released;
        IF @Kind = 1 AND @OldOpen > 0
        BEGIN
            IF @OldLotId IS NULL AND @OldSerialId IS NULL
                UPDATE inv.ReservationBalance SET GenericReservedQty = GenericReservedQty - @OldOpen, ModifiedAt = @Now
                WHERE WarehouseId = @OldWarehouseId AND DepotKey = @OldDepotKey AND ItemVariantId = @OldVariantId;
            ELSE
                UPDATE inv.Stock SET ReservedQty = ReservedQty - @OldOpen
                WHERE WarehouseId = @OldWarehouseId AND DepotKey = @OldDepotKey AND ItemVariantId = @OldVariantId AND LotKey = ISNULL(@OldLotId, 0);
        END;
        UPDATE inv.Reservation SET QtyReleased = QtyReleased + @OldOpen, Status = 6, ModifiedAt = @Now, ModifiedBy = @UserId WHERE Id = @Id;
        INSERT INTO inv.ReservationLog (ReservationId, Action, QtyDelta, QtyReserved, QtyWaiting, QtyConsumed, Status, Reason, CreatedBy)
        VALUES (@Id, 6, -@OldOpen, @Reserved, @Waiting, @Consumed, 6, N'Linia a schimbat gestiunea, articolul, lotul sau seria.', @UserId);
        INSERT INTO @Changes VALUES (@Id, 6, CASE WHEN @Kind = 1 AND @OldOpen > 0 THEN @OldOpen ELSE 0 END);
        SELECT @Id = NULL, @Reserved = 0, @Waiting = 0, @Consumed = 0, @Released = 0;
    END;

    -- Cat se poate bloca acum: disponibilul cheii (fara rezervarea proprie, deja scazuta) si, la rezervarea specifica, liberul lotului sau seriei.
    DECLARE @Cap decimal(19,6) = 0;
    IF @Kind = 1
    BEGIN
        SELECT @Cap = CASE WHEN a.Available <= 0 THEN 0
                           WHEN @IsSpecific = 0 AND @MinExpiry IS NOT NULL AND a.EligibleFree - a.GenericReserved < a.Available
                               THEN CASE WHEN a.EligibleFree - a.GenericReserved > 0 THEN a.EligibleFree - a.GenericReserved ELSE 0 END
                           ELSE a.Available END
        FROM inv.ufn_StockKeyAvailability(@WarehouseId, @DepotKey, @ItemVariantId, @MinExpiry) AS a;
        IF @IsSpecific = 1
        BEGIN
            DECLARE @LotFree decimal(19,6) = ISNULL((SELECT QtyOnHand - ReservedQty FROM inv.Stock
                                                     WHERE WarehouseId = @WarehouseId AND DepotKey = @DepotKey AND ItemVariantId = @ItemVariantId
                                                       AND LotKey = ISNULL(@LotId, 0)), 0);
            IF @SerialId IS NOT NULL AND EXISTS (SELECT 1 FROM inv.Reservation WHERE SerialId = @SerialId AND Kind = 1 AND Status IN (1, 2, 3, 7)
                                                                              AND QtyReserved - QtyConsumed - QtyReleased > 0 AND ISNULL(@Id, 0) <> Id)
                SET @LotFree = 0;
            IF @LotFree < @Cap
                SET @Cap = CASE WHEN @LotFree > 0 THEN @LotFree ELSE 0 END;
        END;
    END;

    DECLARE @Delta decimal(19,6) = 0, @NewReserved decimal(19,6), @NewWaiting decimal(19,6), @Need decimal(19,6), @Open decimal(19,6);
    IF @Kind = 2
        SELECT @NewReserved = CASE WHEN @QtyBase > @Consumed THEN @QtyBase ELSE @Consumed END, @NewWaiting = 0;
    ELSE
    BEGIN
        SET @Open = @Reserved - @Consumed - @Released;
        SET @Need = CASE WHEN @QtyBase > @Consumed THEN @QtyBase - @Consumed ELSE 0 END;
        IF @Need <= @Open
            SELECT @Delta = @Need - @Open, @NewReserved = @Reserved + (@Need - @Open), @NewWaiting = 0;
        ELSE
        BEGIN
            SET @Delta = CASE WHEN @Need - @Open < @Cap THEN @Need - @Open ELSE @Cap END;
            SELECT @NewReserved = @Reserved + @Delta, @NewWaiting = @Need - @Open - @Delta;
        END;
        IF @NewWaiting > 0 AND @AllowWaiting = 0
        BEGIN
            DECLARE @Short nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Disponibil insuficient: se pot rezerva ', FORMAT(@Open + @Delta, N'0.######', 'ro-RO'), N' din ',
                FORMAT(@Need, N'0.######', 'ro-RO'), N'.'));
            THROW 54551, @Short, 1;
        END;
    END;

    DECLARE @Status tinyint = CASE WHEN @NewWaiting > 0 THEN 2
                                   WHEN @Consumed > 0 AND @NewReserved - @Consumed - @Released = 0 THEN 4
                                   WHEN @Consumed > 0 THEN 3 ELSE 1 END;

    IF @Id IS NULL
    BEGIN
        DECLARE @RuleDays smallint, @RulePriority tinyint, @SettingDays smallint;
        SELECT @RuleDays = ExpiryDays, @RulePriority = Priority FROM inv.PartnerReservationRule WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId;
        SET @SettingDays = ISNULL((SELECT ReservationExpiryDays FROM inv.StockSettings WHERE CompanyId = @CompanyId), 14);
        DECLARE @Days smallint = COALESCE(@RuleDays, @SettingDays);
        INSERT INTO inv.Reservation (CompanyId, Kind, DepotId, WarehouseId, ItemVariantId, LotId, SerialId, SourceModule, SourceDocumentType, SourceDocumentId,
            SourceLineId, PartnerId, RequiredDate, Priority, QtyRequested, QtyReserved, QtyWaiting, Status, ExpiresAt, Reason, CreatedBy)
        VALUES (@CompanyId, @Kind, @DepotId, @WarehouseId, @ItemVariantId, @LotId, @SerialId, @SourceModule, @SourceDocumentType, @SourceDocumentId,
            @SourceLineId, @PartnerId, @RequiredDate, COALESCE(@Priority, @RulePriority, 5), @NewReserved + @NewWaiting, @NewReserved, @NewWaiting, @Status,
            COALESCE(@ExpiresAt, CASE WHEN @Days > 0 THEN DATEADD(DAY, @Days, CAST(@Now AS datetime2(0))) END), @Reason, @UserId);
        SET @Id = SCOPE_IDENTITY();
        INSERT INTO @Changes VALUES (@Id, 1, 0);
    END
    ELSE
    BEGIN
        UPDATE inv.Reservation
        SET QtyRequested = @NewReserved + @NewWaiting, QtyReserved = @NewReserved, QtyWaiting = @NewWaiting, Status = @Status,
            SourceDocumentType = @SourceDocumentType, SourceDocumentId = @SourceDocumentId, PartnerId = @PartnerId, RequiredDate = @RequiredDate,
            Priority = COALESCE(@Priority, Priority), ExpiresAt = COALESCE(@ExpiresAt, ExpiresAt), Reason = COALESCE(@Reason, Reason),
            ExpiryWarnedAt = CASE WHEN @ExpiresAt IS NOT NULL AND @ExpiresAt <> ISNULL(ExpiresAt, '19000101') THEN NULL ELSE ExpiryWarnedAt END,
            ModifiedAt = @Now, ModifiedBy = @UserId
        WHERE Id = @Id;
        INSERT INTO @Changes VALUES (@Id, 2, CASE WHEN @Kind = 1 AND @Delta < 0 THEN -@Delta ELSE 0 END);
    END;

    IF @Kind = 1 AND @Delta <> 0
    BEGIN
        IF @IsSpecific = 0
            UPDATE inv.ReservationBalance SET GenericReservedQty = GenericReservedQty + @Delta, ModifiedAt = @Now
            WHERE WarehouseId = @WarehouseId AND DepotKey = @DepotKey AND ItemVariantId = @ItemVariantId;
        ELSE
            UPDATE inv.Stock SET ReservedQty = ReservedQty + @Delta
            WHERE WarehouseId = @WarehouseId AND DepotKey = @DepotKey AND ItemVariantId = @ItemVariantId AND LotKey = ISNULL(@LotId, 0);
    END;

    INSERT INTO inv.ReservationLog (ReservationId, Action, QtyDelta, QtyReserved, QtyWaiting, QtyConsumed, Status, SourceDocumentType, SourceDocumentId,
        Reason, CreatedBy)
    SELECT @Id, c.Action, @Delta, @NewReserved, @NewWaiting, @Consumed, @Status, @SourceDocumentType, @SourceDocumentId, @Reason, @UserId
    FROM @Changes AS c WHERE c.ReservationId = @Id;

    SELECT r.Id AS ReservationId, r.SourceModule, r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId, r.WarehouseId, r.DepotId, r.ItemVariantId, r.LotId,
        r.SerialId, r.Kind, r.QtyRequested, r.QtyReserved - r.QtyConsumed - r.QtyReleased AS QtyReserved, r.QtyWaiting,         r.QtyConsumed, r.Status, c.Action,
                c.QtyFreed
    FROM @Changes AS c
    JOIN inv.Reservation AS r ON r.Id = c.ReservationId
    ORDER BY CASE WHEN r.Id = @Id THEN 1 ELSE 0 END, r.Id;
END;
