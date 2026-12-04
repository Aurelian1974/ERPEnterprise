CREATE OR ALTER PROCEDURE sales.usp_PriceChange_Approve
    @CompanyId  int,
    @Id         int,
    @Today      date,
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Aprobarea unei modificari de pret (02.03, V2 3.3, SP-03): scrie randurile neexcluse ca linii ale listei de la EffectiveFrom, in aceeasi tranzactie.
    -- Modificarea permanenta scrie linii permanente si inchide liniile permanente vechi pe aceeasi tinta si prag (ziua dinainte); modificarea temporara
    -- (cu EffectiveTo) scrie linii temporare si nu inchide nimic (regula 4). Cine a pregatit-o nu o aproba (52116). Doar „De aprobat”, cu data azi sau
    -- mai tarziu (52108). Linie permanenta deja existenta de la aceeasi data (52101); temporara suprapusa sau fara linie permanenta inainte (52119).
    -- Cu EffectiveFrom azi, modificarea intra in vigoare pe loc (starea 4); altfel ramane aprobata (3) pana la jobul zilnic. Intoarce Id, RowVersion, Status.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @EffectiveFrom date, @EffectiveTo date, @PriceListId int, @PreparedBy int;
    SELECT @Status = Status, @EffectiveFrom = EffectiveFrom, @EffectiveTo = EffectiveTo, @PriceListId = PriceListId, @PreparedBy = PreparedBy
    FROM sales.PriceChange WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Modificarea de preț nu există în firmă.', 1;
    IF @PreparedBy = @UserId
        THROW 52116, N'Cine a pregătit modificarea nu o poate aproba.', 1;
    IF @Status <> 2
        THROW 52108, N'Doar o modificare de aprobat se aprobă.', 1;
    IF @EffectiveFrom < @Today
        THROW 52108, N'Data de intrare în vigoare a trecut; întoarceți modificarea în ciornă și alegeți altă dată.', 1;

    DECLARE @New TABLE (ItemVariantId int NULL, ItemId int NULL, TargetKey bigint NOT NULL, MinQty decimal(19,6) NOT NULL, NewPrice decimal(19,6) NOT NULL,
                        MinPrice decimal(19,6) NULL, PRIMARY KEY (TargetKey, MinQty));
    INSERT INTO @New (ItemVariantId, ItemId, TargetKey, MinQty, NewPrice, MinPrice)
    SELECT ItemVariantId, ItemId, CONVERT(bigint, ISNULL(ItemVariantId, 0)) * 4294967296 + CONVERT(bigint, ISNULL(ItemId, 0)), MinQty, NewPrice, MinPrice
    FROM sales.PriceChangeLine WHERE PriceChangeId = @Id AND IsExcluded = 0;
    IF @@ROWCOUNT = 0
        THROW 52108, N'Modificarea nu are niciun rând de aplicat.', 1;

    IF @EffectiveTo IS NULL
    BEGIN
        IF EXISTS (SELECT 1 FROM @New AS n JOIN sales.PriceListLine AS x WITH (UPDLOCK, HOLDLOCK)
                   ON x.PriceListId = @PriceListId AND x.TargetKey = n.TargetKey AND x.MinQty = n.MinQty AND x.ValidFrom = @EffectiveFrom AND x.IsTemporary = 0)
            THROW 52101, N'Lista are deja o linie permanentă de la aceeași dată pe unul dintre articole.', 1;
    END
    ELSE
    BEGIN
        IF EXISTS (SELECT 1 FROM @New AS n JOIN sales.PriceListLine AS x WITH (UPDLOCK, HOLDLOCK)
                   ON x.PriceListId = @PriceListId AND x.TargetKey = n.TargetKey AND x.MinQty = n.MinQty AND x.IsTemporary = 1
                      AND x.ValidFrom <= @EffectiveTo AND x.ValidTo >= @EffectiveFrom)
            THROW 52119, N'Perioada se suprapune cu o linie temporară existentă pe unul dintre articole.', 1;
        IF EXISTS (SELECT 1 FROM @New AS n WHERE NOT EXISTS (SELECT 1 FROM sales.PriceListLine AS x
                   WHERE x.PriceListId = @PriceListId AND x.TargetKey = n.TargetKey AND x.IsTemporary = 0 AND x.ValidFrom <= @EffectiveFrom))
            THROW 52119, N'Un preț temporar are nevoie de o linie permanentă a articolului de la care să înceapă: după perioadă prețul revine la ea.', 1;
    END;

    INSERT INTO sales.PriceListLine (PriceListId, ItemVariantId, ItemId, MinQty, Price, MinPrice, ValidFrom, ValidTo, IsTemporary, PriceChangeId, CreatedBy)
    SELECT @PriceListId, ItemVariantId, ItemId, MinQty, NewPrice, MinPrice, @EffectiveFrom, @EffectiveTo, CASE WHEN @EffectiveTo IS NULL THEN 0 ELSE 1 END,
           @Id, @UserId
    FROM @New;

    IF @EffectiveTo IS NULL
        WITH Chain AS (
            SELECT x.ValidTo, x.ModifiedAt, x.ModifiedBy, LEAD(x.ValidFrom) OVER (PARTITION BY x.TargetKey, x.MinQty ORDER BY x.ValidFrom) AS NextFrom
            FROM sales.PriceListLine AS x
            WHERE x.PriceListId = @PriceListId AND x.IsTemporary = 0
              AND EXISTS (SELECT 1 FROM @New AS n WHERE n.TargetKey = x.TargetKey AND n.MinQty = x.MinQty)
        )
        UPDATE Chain SET ValidTo = DATEADD(day, -1, NextFrom), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE ISNULL(ValidTo, '99991231') <> ISNULL(DATEADD(day, -1, NextFrom), '99991231');

    UPDATE sales.PriceChange
    SET Status = CASE WHEN @EffectiveFrom <= @Today THEN 4 ELSE 3 END, ApprovedBy = @UserId, ApprovedAt = SYSUTCDATETIME(),
        AppliedAt = CASE WHEN @EffectiveFrom <= @Today THEN SYSUTCDATETIME() END, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id AND RowVersion = @RowVersion;

    IF @@ROWCOUNT = 0
        THROW 52017, N'Modificarea de preț a fost schimbată de alt utilizator; reîncărcați datele.', 1;

    COMMIT TRANSACTION;

    SELECT Id, RowVersion, Status FROM sales.PriceChange WHERE Id = @Id;
END;
