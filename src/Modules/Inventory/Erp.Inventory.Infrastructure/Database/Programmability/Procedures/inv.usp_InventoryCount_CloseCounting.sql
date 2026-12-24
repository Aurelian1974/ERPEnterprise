CREATE OR ALTER PROCEDURE inv.usp_InventoryCount_CloseCounting
    @CompanyId  int,
    @Id         bigint,
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Inchiderea numararii (02.05, S6 3.3, 3.4): toate cheile din instantaneu au cantitate sau zero confirmat in runda 1 (54654), nicio
    -- renumarare ceruta nu lipseste (54655); diferentele (faptic − scriptic) pe fiecare cheie, cu costul unitar si valoarea; gestiunea blocata de
    -- inventar (modul 1) se deblocheaza, iar inghetarea articolelor (modul 2) se termina odata cu starea „numarare inchisa”.
    -- Cifrele (SP-29): inventarul (Status) 2 in numarare, 3 numarare inchisa; rotunjirea implicita: 2 zecimale, modul 1 (jumatatea se departeaza de zero).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);
    -- Cantitate x cost sau pret: operanzii adusi la decimal(19,6) si decimal(18,6), ca produsul (12 zecimale) sa nu fie scurtat inaintea functiei, care il primeste la 10.

    DECLARE @Status tinyint, @Version binary(8), @WarehouseId int, @Number nvarchar(40);
    SELECT @Status = Status, @Version = RowVersion, @WarehouseId = WarehouseId, @Number = Number
    FROM inv.InventoryCount WITH (UPDLOCK, ROWLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 54018, N'Inventarul nu există în firma curentă.', 1;
    IF @Version <> @RowVersion
        THROW 54014, N'Inventarul a fost modificat de alt utilizator; reîncărcați datele.', 1;
    IF @Status <> 2
        THROW 54653, N'Numărarea se închide doar la un inventar în numărare.', 1;

    SELECT * INTO #Keys FROM inv.ufn_InventoryCountKeys(@Id);

    DECLARE @Missing int = (SELECT COUNT(*) FROM #Keys WHERE InSnapshot = 1 AND R1 IS NULL);
    IF @Missing > 0
    BEGIN
        DECLARE @MissingMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(@Missing, N' linii din evidență nu au cantitate numărată și nici zero confirmat.'));
        THROW 54654, @MissingMessage, 1;
    END;
    DECLARE @Pending int = (SELECT COUNT(*) FROM #Keys WHERE FinalQty IS NULL);
    IF @Pending > 0
    BEGIN
        DECLARE @PendingMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(@Pending, N' linii cer renumărare și nu au fost renumărate.'));
        THROW 54655, @PendingMessage, 1;
    END;

    INSERT INTO inv.InventoryDifference (InventoryCountId, ItemVariantId, LotId, SerialId, BinCode, NewLotCode, NewExpiryDate, BookQty, CountedQty, UnitCost,
        DiffValue, IsForeignSerial, CreatedBy)
    SELECT @Id, k.ItemVariantId, k.LotId, k.SerialId, k.BinCode, k.NewLotCode, k.NewExpiryDate, k.BookQty, k.FinalQty, k.UnitCost,
        CASE WHEN k.IsForeignSerial = 1 THEN 0 ELSE (SELECT CAST(CASE WHEN k.FinalQty < k.BookQty THEN -rnd.Amount ELSE rnd.Amount END AS decimal(19,2)) FROM core.fn_RoundAmount(CAST(ABS(k.FinalQty - k.BookQty) AS decimal(19,6)) * CAST(k.UnitCost AS decimal(18,6)), @AmountDecimals, @RoundingMode) AS rnd) END, k.IsForeignSerial, @UserId
    FROM #Keys AS k;

    IF EXISTS (SELECT 1 FROM inv.Warehouse WHERE Id = @WarehouseId AND IsBlocked = 1 AND BlockReason = CONCAT(N'Inventar ', @Number))
    BEGIN
        DECLARE @Ignored TABLE (Id int, RowVersion binary(8), DimensionValueId int, IsActive bit);
        INSERT INTO @Ignored EXEC inv.usp_Warehouse_SetBlocked @CompanyId = @CompanyId, @Id = @WarehouseId, @IsBlocked = 0, @RowVersion = NULL,
            @UserId = @UserId;
    END;

    UPDATE inv.InventoryCount SET Status = 3, CountingClosedAt = SYSUTCDATETIME(), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;

    SELECT c.Id, c.Number, c.RowVersion, c.WarehouseId,
        (SELECT COUNT(*) FROM inv.InventoryDifference WHERE InventoryCountId = @Id AND DiffQty <> 0) AS DifferenceLines,
        ISNULL((SELECT SUM(DiffValue) FROM inv.InventoryDifference WHERE InventoryCountId = @Id AND DiffValue > 0), 0) AS PlusValue,
        ISNULL((SELECT -SUM(DiffValue) FROM inv.InventoryDifference WHERE InventoryCountId = @Id AND DiffValue < 0), 0) AS MinusValue
    FROM inv.InventoryCount AS c WHERE c.Id = @Id;
END;
