CREATE OR ALTER PROCEDURE sales.usp_PriceChange_SetStatus
    @CompanyId  int,
    @Id         int,
    @Action     tinyint,
    @Today      date,
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Pasii unei modificari de pret (02.03, V2 3.3), in afara aprobarii: 1 trimitere la aprobare (ciorna cu randuri, data azi sau mai tarziu),
    -- 2 intoarcere in ciorna (de aprobat), 3 anulare (ciorna, de aprobat sau aprobata inca neintrata in vigoare: liniile scrise se sterg si liniile
    -- permanente vechi se redeschid). Starea gresita, fara randuri sau data trecuta: 52108. Lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @EffectiveFrom date, @PriceListId int, @Rows int;
    SELECT @Status = Status, @EffectiveFrom = EffectiveFrom, @PriceListId = PriceListId
    FROM sales.PriceChange WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Modificarea de preț nu există în firmă.', 1;

    IF @Action = 1
    BEGIN
        IF @Status <> 1
            THROW 52108, N'Doar o modificare în ciornă se trimite la aprobare.', 1;
        IF @EffectiveFrom < @Today
            THROW 52108, N'Data de intrare în vigoare a trecut; alegeți azi sau o dată viitoare.', 1;
        IF NOT EXISTS (SELECT 1 FROM sales.PriceChangeLine WHERE PriceChangeId = @Id AND IsExcluded = 0)
            THROW 52108, N'Modificarea nu are niciun rând de aplicat.', 1;
        UPDATE sales.PriceChange SET Status = 2, SubmittedAt = SYSUTCDATETIME(), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id AND RowVersion = @RowVersion;
        SET @Rows = @@ROWCOUNT;
    END
    ELSE IF @Action = 2
    BEGIN
        IF @Status <> 2
            THROW 52108, N'Doar o modificare de aprobat se întoarce în ciornă.', 1;
        UPDATE sales.PriceChange SET Status = 1, SubmittedAt = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id AND RowVersion = @RowVersion;
        SET @Rows = @@ROWCOUNT;
    END
    ELSE IF @Action = 3
    BEGIN
        IF @Status NOT IN (1, 2, 3) OR (@Status = 3 AND @EffectiveFrom <= @Today)
            THROW 52108, N'Modificarea a intrat deja în vigoare sau e anulată; prețurile se schimbă cu o modificare nouă.', 1;
        UPDATE sales.PriceChange SET Status = 9, CancelledAt = SYSUTCDATETIME(), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id AND RowVersion = @RowVersion;
        SET @Rows = @@ROWCOUNT;

        IF @Rows = 1 AND @Status = 3
        BEGIN
            DECLARE @Keys TABLE (TargetKey bigint NOT NULL, MinQty decimal(19,6) NOT NULL, PRIMARY KEY (TargetKey, MinQty));
            DELETE FROM sales.PriceListLine OUTPUT deleted.TargetKey, deleted.MinQty INTO @Keys WHERE PriceChangeId = @Id AND IsTemporary = 0;
            DELETE FROM sales.PriceListLine WHERE PriceChangeId = @Id;

            WITH Chain AS (
                SELECT x.ValidTo, x.ModifiedAt, x.ModifiedBy, LEAD(x.ValidFrom) OVER (PARTITION BY x.TargetKey, x.MinQty ORDER BY x.ValidFrom) AS NextFrom
                FROM sales.PriceListLine AS x
                WHERE x.PriceListId = @PriceListId AND x.IsTemporary = 0
                  AND EXISTS (SELECT 1 FROM @Keys AS k WHERE k.TargetKey = x.TargetKey AND k.MinQty = x.MinQty)
            )
            UPDATE Chain SET ValidTo = DATEADD(day, -1, NextFrom), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
            WHERE ISNULL(ValidTo, '99991231') <> ISNULL(DATEADD(day, -1, NextFrom), '99991231');
        END;
    END
    ELSE
        THROW 52019, N'Acțiunea nu e cunoscută.', 1;

    IF @Rows = 0
        THROW 52017, N'Modificarea de preț a fost schimbată de alt utilizator; reîncărcați datele.', 1;

    COMMIT TRANSACTION;

    SELECT Id, RowVersion FROM sales.PriceChange WHERE Id = @Id;
END;
