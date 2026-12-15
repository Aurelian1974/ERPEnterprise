CREATE OR ALTER PROCEDURE inv.usp_InventoryList_Lines
    @CompanyId        int,
    @InventoryCountId bigint,
    @ListNo           int,
    @ShowBook         bit = 0
AS
BEGIN
    -- O lista de numarare (02.05, S6 3.2, 3.3; macheta s6-02): cheile listei (din instantaneu si gasite la numarare), cu rundele si cererea de
    -- renumarare. Numararea oarba (regula 4): fara @ShowBook (dreptul Inv.Count.ViewBook) scripticul, diferenta si rundele anterioare nu se intorc
    -- cat timp numararea e deschisa; dupa inchiderea numararii se intorc tuturor.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @IsBlind bit, @ListId int;
    SELECT @Status = c.Status, @IsBlind = c.IsBlind, @ListId = l.Id
    FROM inv.InventoryCount AS c JOIN inv.InventoryList AS l ON l.InventoryCountId = c.Id AND l.ListNo = @ListNo
    WHERE c.Id = @InventoryCountId AND c.CompanyId = @CompanyId;
    IF @ListId IS NULL
        RETURN;
    DECLARE @Visible bit = CASE WHEN @ShowBook = 1 OR @IsBlind = 0 OR @Status >= 3 THEN 1 ELSE 0 END;

    SELECT k.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, u.Code AS BaseUomCode, k.LotId, lot.LotCode, lot.CkuCode, lot.ExpiryDate,
        k.NewLotCode, k.NewExpiryDate, k.SerialId, ser.SerialNo, k.BinCode, CAST(k.InSnapshot AS bit) AS InSnapshot,
        CASE WHEN @Visible = 1 THEN k.BookQty END AS BookQty,
        CASE WHEN @Visible = 1 OR k.NeedsRound2 = 0 THEN k.R1 END AS R1,
        CASE WHEN @Visible = 1 OR k.NeedsRound3 = 0 THEN k.R2 END AS R2, k.R3,
        CAST(CASE WHEN k.R1 IS NOT NULL THEN 1 ELSE 0 END AS bit) AS IsCounted,
        CAST(CASE WHEN k.NeedsRound2 = 1 AND k.R2 IS NULL THEN 2 WHEN k.NeedsRound3 = 1 AND k.R3 IS NULL THEN 3 END AS tinyint) AS RecountRound,
        CASE WHEN @Visible = 1 THEN k.FinalQty END AS FinalQty, CAST(k.IsForeignSerial AS bit) AS IsForeignSerial, fw.Code AS ForeignWarehouseCode, k.UnitCost
    FROM inv.ufn_InventoryCountKeys(@InventoryCountId) AS k
    JOIN core.ItemVariant AS v ON v.Id = k.ItemVariantId
    JOIN core.Item AS i ON i.Id = v.ItemId
    LEFT JOIN core.UnitOfMeasure AS u ON u.Id = i.BaseUomId
    LEFT JOIN inv.Lot AS lot ON lot.Id = k.LotId
    LEFT JOIN inv.Serial AS ser ON ser.Id = k.SerialId
    LEFT JOIN inv.Warehouse AS fw ON fw.Id = k.ForeignWarehouseId
    WHERE k.InventoryListId = @ListId
    ORDER BY v.Code, lot.ExpiryDate, lot.LotCode, ser.SerialNo, k.NewLotCode;
END;
