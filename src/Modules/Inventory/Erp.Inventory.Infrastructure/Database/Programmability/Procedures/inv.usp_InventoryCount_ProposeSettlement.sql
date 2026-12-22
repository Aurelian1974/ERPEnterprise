CREATE OR ALTER PROCEDURE inv.usp_InventoryCount_ProposeSettlement
    @CompanyId int,
    @Id        bigint,
    @UserId    int
AS
BEGIN
    -- Propunerea automata a cauzelor (02.05, S6 3.5–3.8), dupa inchiderea numararii; rescrie stabilirea existenta a inventarului:
    --   1. corectiile de lot: minus si plus pe acelasi articol, pe loturi diferite (fara serii; documentul SL la finalizare);
    --   2. compensarile: minus si plus pe articole din aceeasi grupa de confuzie valabila la data de referinta, in ordinea costului unitar cel mai
    --      apropiat; diferenta de valoare (minusul mai scump) se impută gestionarului;
    --   3. perisabilitatea: pe articol, pana la norma admisa, repartizata pe cheile cu minus, doar pe minusuri;
    --   4. la inventarul de predare, restul minusurilor se propune imputabil gestionarului care preda; la celelalte ramane de stabilit.
    -- Seriile gasite in alta gestiune nu intra in stabilire. Inventarul nu e cu numararea inchisa: 54653.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);

    DECLARE @Status tinyint, @CountType tinyint, @RefDate date;
    SELECT @Status = Status, @CountType = CountType, @RefDate = CAST(CAST(ReferenceAt AS datetime2(3)) AT TIME ZONE 'UTC' AT TIME ZONE N'GTB Standard Time' AS date)
    FROM inv.InventoryCount WITH (UPDLOCK, ROWLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 54018, N'Inventarul nu există în firma curentă.', 1;
    IF @Status <> 3
        THROW 54653, N'Cauzele se stabilesc după închiderea numărării și înainte de încheierea stabilirii.', 1;

    DECLARE @Keeper int = (SELECT EmployeeId FROM inv.ufn_InventoryKeeper(@Id));

    DELETE FROM inv.InventoryImputation WHERE InventoryCountId = @Id;
    DELETE FROM inv.InventoryCompensation WHERE InventoryCountId = @Id;
    UPDATE inv.InventoryDifference
    SET ShrinkageQty = 0, ShrinkageNormId = NULL, CompensatedQty = 0, LotCorrectionQty = 0, ChargeableQty = 0, NonChargeableQty = 0,
        NonChargeableReason = NULL, ReplacementPrice = ISNULL(ReplacementPrice, UnitCost), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE InventoryCountId = @Id;

    CREATE TABLE #D (Id bigint NOT NULL PRIMARY KEY, ItemVariantId int NOT NULL, SerialId int NULL, HasLot bit NOT NULL, UnitCost decimal(19,6) NOT NULL,
        Rem decimal(19,6) NOT NULL, Sign smallint NOT NULL);
    INSERT INTO #D (Id, ItemVariantId, SerialId, HasLot, UnitCost, Rem, Sign)
    SELECT Id, ItemVariantId, SerialId, CASE WHEN LotId IS NOT NULL OR NewLotCode IS NOT NULL THEN 1 ELSE 0 END, UnitCost, ABS(DiffQty), SIGN(DiffQty)
    FROM inv.InventoryDifference WHERE InventoryCountId = @Id AND DiffQty <> 0 AND IsForeignSerial = 0;

    DECLARE @M bigint, @P bigint, @Q decimal(19,6), @MC decimal(19,6), @PC decimal(19,6), @G int, @PairId int;

    -- 1. Corectiile de lot.
    WHILE 1 = 1
    BEGIN
        SELECT TOP (1) @M = m.Id, @P = p.Id, @Q = IIF(m.Rem < p.Rem, m.Rem, p.Rem), @MC = m.UnitCost, @PC = p.UnitCost
        FROM #D AS m
        JOIN #D AS p ON p.ItemVariantId = m.ItemVariantId AND p.Sign = 1 AND p.Rem > 0 AND p.SerialId IS NULL AND p.HasLot = 1
        WHERE m.Sign = -1 AND m.Rem > 0 AND m.SerialId IS NULL AND m.HasLot = 1
        ORDER BY m.ItemVariantId, m.Id, p.Id;
        IF @@ROWCOUNT = 0
            BREAK;
        INSERT INTO inv.InventoryCompensation (InventoryCountId, Kind, MinusDifferenceId, PlusDifferenceId, Qty, MinusUnitCost, PlusUnitCost, IsProposed, CreatedBy)
        VALUES (@Id, 2, @M, @P, @Q, @MC, @PC, 1, @UserId);
        UPDATE #D SET Rem = Rem - @Q WHERE Id IN (@M, @P);
    END;

    -- 2. Compensarile.
    WHILE 1 = 1
    BEGIN
        SELECT TOP (1) @M = m.Id, @P = p.Id, @Q = IIF(m.Rem < p.Rem, m.Rem, p.Rem), @MC = m.UnitCost, @PC = p.UnitCost, @G = g.Id
        FROM #D AS m
        JOIN #D AS p ON p.Sign = 1 AND p.Rem > 0 AND p.ItemVariantId <> m.ItemVariantId
        CROSS APPLY (
            SELECT TOP (1) g.Id
            FROM inv.ConfusableGroup AS g
            JOIN inv.ConfusableGroupItem AS a ON a.ConfusableGroupId = g.Id AND a.ItemVariantId = m.ItemVariantId
            JOIN inv.ConfusableGroupItem AS b ON b.ConfusableGroupId = g.Id AND b.ItemVariantId = p.ItemVariantId
            WHERE g.CompanyId = @CompanyId AND g.ValidFrom <= @RefDate AND (g.ValidTo IS NULL OR g.ValidTo >= @RefDate)
            ORDER BY g.Id
        ) AS g
        WHERE m.Sign = -1 AND m.Rem > 0
        ORDER BY m.Id, ABS(m.UnitCost - p.UnitCost), p.Id;
        IF @@ROWCOUNT = 0
            BREAK;
        -- Diferenta de valoare (minusul mai scump), rotunjita cu modul firmei; operanzii adusi la decimal(19,6) si decimal(18,6).
        INSERT INTO inv.InventoryCompensation (InventoryCountId, Kind, MinusDifferenceId, PlusDifferenceId, ConfusableGroupId, Qty, MinusUnitCost, PlusUnitCost,
            ValueDiff, IsProposed, CreatedBy)
        VALUES (@Id, 1, @M, @P, @G, @Q, @MC, @PC,
            CASE WHEN @Q * (@MC - @PC) > 0
                THEN (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(CAST(@Q AS decimal(19,6)) * CAST(@MC - @PC AS decimal(18,6)), @AmountDecimals, @RoundingMode) AS rnd)
                ELSE 0 END, 1, @UserId);
        SET @PairId = SCOPE_IDENTITY();
        IF @Keeper IS NOT NULL
            INSERT INTO inv.InventoryImputation (InventoryCountId, InventoryCompensationId, EmployeeId, SharePct, CreatedBy)
            SELECT @Id, @PairId, @Keeper, 100, @UserId FROM inv.InventoryCompensation WHERE Id = @PairId AND ValueDiff > 0;
        UPDATE #D SET Rem = Rem - @Q WHERE Id IN (@M, @P);
    END;

    -- 3. Perisabilitatea, pe articol, repartizata pe cheile cu minus in ordinea lor.
    CREATE TABLE #S (Id bigint NOT NULL PRIMARY KEY, Qty decimal(19,6) NOT NULL, NormId int NOT NULL);
    WITH s AS (
        SELECT d.Id, d.Rem, f.AdmittedQty, f.ShrinkageNormId,
            SUM(d.Rem) OVER (PARTITION BY d.ItemVariantId ORDER BY d.Id ROWS UNBOUNDED PRECEDING) - d.Rem AS Before
        FROM #D AS d
        JOIN inv.ufn_InventoryShrinkage(@Id) AS f ON f.ItemVariantId = d.ItemVariantId
        WHERE d.Sign = -1 AND d.Rem > 0 AND f.AdmittedQty > 0
    )
    INSERT INTO #S (Id, Qty, NormId)
    SELECT Id, CASE WHEN AdmittedQty - Before >= Rem THEN Rem ELSE AdmittedQty - Before END, ShrinkageNormId
    FROM s WHERE AdmittedQty > Before;

    UPDATE d SET ShrinkageQty = s.Qty, ShrinkageNormId = s.NormId
    FROM inv.InventoryDifference AS d JOIN #S AS s ON s.Id = d.Id;
    UPDATE x SET Rem = x.Rem - s.Qty FROM #D AS x JOIN #S AS s ON s.Id = x.Id;

    -- 4. Predarea: restul minusurilor, imputabil gestionarului care preda.
    IF @CountType = 3 AND @Keeper IS NOT NULL
    BEGIN
        UPDATE d SET ChargeableQty = x.Rem
        FROM inv.InventoryDifference AS d JOIN #D AS x ON x.Id = d.Id
        WHERE x.Sign = -1 AND x.Rem > 0;
        INSERT INTO inv.InventoryImputation (InventoryCountId, InventoryDifferenceId, EmployeeId, SharePct, CreatedBy)
        SELECT @Id, x.Id, @Keeper, 100, @UserId FROM #D AS x WHERE x.Sign = -1 AND x.Rem > 0;
    END;

    EXEC inv.usp_InventoryDifference_SyncPairs @InventoryCountId = @Id, @UserId = @UserId;
    UPDATE inv.InventoryCount SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;

    SELECT
        (SELECT COUNT(*) FROM inv.InventoryCompensation WHERE InventoryCountId = @Id AND Kind = 2) AS LotCorrections,
        (SELECT COUNT(*) FROM inv.InventoryCompensation WHERE InventoryCountId = @Id AND Kind = 1) AS Compensations,
        (SELECT COUNT(*) FROM inv.InventoryDifference WHERE InventoryCountId = @Id AND ShrinkageQty > 0) AS ShrinkageLines,
        (SELECT COUNT(*) FROM inv.InventoryDifference WHERE InventoryCountId = @Id AND IsForeignSerial = 0 AND DiffQty < 0 AND SettledQty < -DiffQty)
            AS UnsettledLines;
END;
