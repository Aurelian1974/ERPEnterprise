CREATE OR ALTER PROCEDURE inv.usp_InventoryCompensation_Save
    @CompanyId         int,
    @InventoryCountId  bigint,
    @Kind              tinyint,
    @MinusDifferenceId bigint,
    @PlusDifferenceId  bigint,
    @Qty               decimal(19,6),
    @EmployeeId        int = NULL,
    @UserId            int
AS
BEGIN
    -- O pereche minus ↔ plus stabilita de comisie (02.05, S6 3.6): 1 compensare intre articole diferite din aceeasi grupa de confuzie valabila
    -- la data de referinta, 2 corectie de lot pe acelasi articol (fara serii). Ambele diferente sunt ale inventarului, minusul si plusul au
    -- rest nestabilit cel putin cat cantitatea (54658). Diferenta de valoare a compensarii (minusul mai scump) se impută gestionarului sau
    -- angajatului dat (54664 daca nu exista). Inventarul nu e cu numararea inchisa: 54653. Diferenta de valoare se rotunjeste cu modul firmei
    -- (cantitate x diferenta de cost, cu operanzii adusi la decimal(19,6) si decimal(18,6)) si se imputa numai daca ramane peste zero.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);

    DECLARE @Status tinyint, @RefDate date;
    SELECT @Status = Status, @RefDate = CAST(CAST(ReferenceAt AS datetime2(3)) AT TIME ZONE 'UTC' AT TIME ZONE N'GTB Standard Time' AS date)
    FROM inv.InventoryCount WITH (UPDLOCK, ROWLOCK) WHERE Id = @InventoryCountId AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 54018, N'Inventarul nu există în firma curentă.', 1;
    IF @Status <> 3
        THROW 54653, N'Cauzele se stabilesc după închiderea numărării și înainte de încheierea stabilirii.', 1;

    DECLARE @ML int, @PL bit, @MV int, @MS int, @MRem decimal(19,6), @MC decimal(19,6), @PV int, @PS int, @PRem decimal(19,6), @PC decimal(19,6);
    SELECT @ML = LotId, @MV = ItemVariantId, @MS = SerialId, @MRem = -DiffQty - SettledQty, @MC = UnitCost
    FROM inv.InventoryDifference WITH (UPDLOCK) WHERE Id = @MinusDifferenceId AND InventoryCountId = @InventoryCountId AND DiffQty < 0 AND IsForeignSerial = 0;
    SELECT @PL = CASE WHEN LotId IS NOT NULL OR NewLotCode IS NOT NULL THEN 1 ELSE 0 END, @PV = ItemVariantId, @PS = SerialId, @PRem = DiffQty - CompensatedQty - LotCorrectionQty, @PC = UnitCost
    FROM inv.InventoryDifference WITH (UPDLOCK) WHERE Id = @PlusDifferenceId AND InventoryCountId = @InventoryCountId AND DiffQty > 0 AND IsForeignSerial = 0;
    IF @MV IS NULL OR @PV IS NULL
        THROW 54658, N'Perechea leagă un minus și un plus ale aceluiași inventar.', 1;
    IF @Qty <= 0 OR @Qty > @MRem OR @Qty > @PRem
        THROW 54658, N'Cantitatea perechii depășește restul nestabilit al minusului sau al plusului.', 1;

    DECLARE @GroupId int;
    IF @Kind = 2 AND (@MV <> @PV OR @MS IS NOT NULL OR @PS IS NOT NULL OR @ML IS NULL OR @PL = 0)
        THROW 54658, N'Corecția de lot leagă două loturi ale aceluiași articol.', 1;
    IF @Kind = 1
    BEGIN
        SELECT TOP (1) @GroupId = g.Id
        FROM inv.ConfusableGroup AS g
        JOIN inv.ConfusableGroupItem AS a ON a.ConfusableGroupId = g.Id AND a.ItemVariantId = @MV
        JOIN inv.ConfusableGroupItem AS b ON b.ConfusableGroupId = g.Id AND b.ItemVariantId = @PV
        WHERE g.CompanyId = @CompanyId AND g.ValidFrom <= @RefDate AND (g.ValidTo IS NULL OR g.ValidTo >= @RefDate) AND @MV <> @PV
        ORDER BY g.Id;
        IF @GroupId IS NULL
            THROW 54658, N'Compensarea se face doar între sortimente diferite din aceeași grupă de confuzie aprobată.', 1;
    END;
    IF @Kind NOT IN (1, 2)
        THROW 54658, N'Perechea e o compensare sau o corecție de lot.', 1;

    DECLARE @ValueDiff decimal(19,2) = CASE WHEN @Kind = 1 AND @Qty * (@MC - @PC) > 0
        THEN (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(CAST(@Qty AS decimal(19,6)) * CAST(@MC - @PC AS decimal(18,6)), @AmountDecimals, @RoundingMode) AS rnd)
        ELSE 0 END;
    INSERT INTO inv.InventoryCompensation (InventoryCountId, Kind, MinusDifferenceId, PlusDifferenceId, ConfusableGroupId, Qty, MinusUnitCost, PlusUnitCost,
        ValueDiff, CreatedBy)
    VALUES (@InventoryCountId, @Kind, @MinusDifferenceId, @PlusDifferenceId, @GroupId, @Qty, @MC, @PC, @ValueDiff, @UserId);
    DECLARE @PairId int = SCOPE_IDENTITY();

    IF @ValueDiff > 0
    BEGIN
        SET @EmployeeId = ISNULL(@EmployeeId, (SELECT EmployeeId FROM inv.ufn_InventoryKeeper(@InventoryCountId)));
        IF @EmployeeId IS NULL OR NOT EXISTS (SELECT 1 FROM core.Employee WHERE Id = @EmployeeId AND CompanyId = @CompanyId)
            THROW 54664, N'Diferența de valoare a compensării se impută: alegeți angajatul (gestiunea nu are gestionar titular).', 1;
        INSERT INTO inv.InventoryImputation (InventoryCountId, InventoryCompensationId, EmployeeId, SharePct, CreatedBy)
        VALUES (@InventoryCountId, @PairId, @EmployeeId, 100, @UserId);
    END;

    EXEC inv.usp_InventoryDifference_SyncPairs @InventoryCountId = @InventoryCountId, @UserId = @UserId;

    SELECT @PairId AS Id;
END;
