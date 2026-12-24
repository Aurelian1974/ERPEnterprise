CREATE OR ALTER PROCEDURE inv.usp_InventoryCountLine_Record
    @CompanyId        int,
    @InventoryCountId bigint,
    @ListNo           int,
    @ClientLineId     nvarchar(64),
    @Round            tinyint = 1,
    @ItemVariantId    int,
    @LotId            int = NULL,
    @LotCode          nvarchar(40) = NULL,
    @ExpiryDate       date = NULL,
    @ConfirmNewExpiry bit = 0,
    @SerialId         int = NULL,
    @SerialNo         nvarchar(60) = NULL,
    @UomId            int = NULL,
    @Qty              decimal(19,6),
    @IsZeroConfirmed  bit = 0,
    @BinCode          nvarchar(40) = NULL,
    @UserId           int
AS
BEGIN
    -- O numarare pe o lista (02.05, S6 3.2), idempotenta pe (lista, ClientLineId): retrimiterea intoarce linia existenta. Cantitatea in orice UM a
    -- articolului (factorul din core.ItemUom, apoi din setul de UM), convertita in UM de baza. Cheia urmeaza urmarirea articolului (regula 3):
    --   lot: lotul dat sau gasit dupa cod si termen; cod cunoscut cu alt termen cere confirmarea (54661), apoi devine lot nou; cod necunoscut = lot
    --   nou (creat la finalizare); fara lot = lotul tehnic NEIDENTIFICAT;
    --   serie: seria data sau gasita dupa numar, cantitatea 1; aceeasi serie de doua ori in aceeasi runda: 54660; seria in evidenta in alta
    --   gestiune a firmei se marcheaza (nu e plus, S6 3.6); seria necunoscuta sau din evidenta altei firme: 54461.
    -- Inventarul nu e in numarare sau lista e inchisa: 54653.
    -- Cifrele (SP-29): inventarul (Status) 2 in numarare; lista (InventoryList.Status) 1 deschisa; urmarirea (TrackingMode) 0 fara, 1 lot, 2 lot si termen, 3 serie,
    -- 4 serie si lot; seria (Serial.Status) 1 in stoc.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @ListId int, @ListStatus tinyint, @Status tinyint, @WarehouseId int;
    SELECT @ListId = l.Id, @ListStatus = l.Status, @Status = c.Status, @WarehouseId = c.WarehouseId
    FROM inv.InventoryCount AS c
    JOIN inv.InventoryList AS l ON l.InventoryCountId = c.Id AND l.ListNo = @ListNo
    WHERE c.Id = @InventoryCountId AND c.CompanyId = @CompanyId;
    IF @ListId IS NULL
        THROW 54018, N'Lista de numărare nu există în acest inventar.', 1;

    IF EXISTS (SELECT 1 FROM inv.InventoryCountLine WHERE InventoryListId = @ListId AND ClientLineId = @ClientLineId)
    BEGIN
        SELECT Id, InventoryListId, Round, ItemVariantId, LotId, NewLotCode, NewExpiryDate, SerialId, QtyBase, IsZeroConfirmed, IsForeignSerial,
            CAST(1 AS bit) AS Replayed
        FROM inv.InventoryCountLine WHERE InventoryListId = @ListId AND ClientLineId = @ClientLineId;
        RETURN;
    END;

    IF @Status <> 2 OR @ListStatus <> 1
        THROW 54653, N'Numărarea se înregistrează doar pe un inventar în numărare, pe o listă deschisă.', 1;
    IF @Round NOT BETWEEN 1 AND 3 OR @Qty < 0 OR (@IsZeroConfirmed = 1 AND @Qty <> 0)
        THROW 54104, N'Cantitatea numărată e pozitivă (sau zero confirmat), în runda 1, 2 sau 3.', 1;

    DECLARE @ItemId int, @UomSetId int, @BaseUomId int, @Tracking tinyint;
    SELECT @ItemId = i.Id, @UomSetId = i.UomSetId, @BaseUomId = i.BaseUomId, @Tracking = ISNULL(s.TrackingMode, 0)
    FROM core.ItemVariant AS v JOIN core.Item AS i ON i.Id = v.ItemId
    LEFT JOIN inv.ItemStockSettings AS s ON s.CompanyId = @CompanyId AND s.ItemId = i.Id
    WHERE v.Id = @ItemVariantId AND i.IsStockable = 1;
    IF @ItemId IS NULL
        THROW 54105, N'Articolul nu există sau nu este stocabil.', 1;

    DECLARE @Factor decimal(19,6) = CASE WHEN @UomId IS NULL OR @UomId = @BaseUomId THEN 1 END;
    IF @Factor IS NULL
        SET @Factor = COALESCE((SELECT FactorToBase FROM core.ItemUom WHERE ItemId = @ItemId AND UomId = @UomId),
                               (SELECT FactorToBase FROM core.UomSetLine WHERE UomSetId = @UomSetId AND UomId = @UomId));
    IF @Factor IS NULL
        THROW 54018, N'Unitatea de măsură nu este a articolului.', 1;

    DECLARE @NewLotCode nvarchar(40), @NewExpiry date, @Foreign bit = 0, @ForeignWarehouseId int;

    IF @Tracking IN (3, 4)
    BEGIN
        IF @SerialId IS NULL AND @SerialNo IS NOT NULL
            SET @SerialId = (SELECT Id FROM inv.Serial
                             WHERE CompanyId = @CompanyId AND ItemVariantId = @ItemVariantId AND SerialNo = @SerialNo);
        IF @SerialId IS NULL AND @IsZeroConfirmed = 0
        BEGIN
            IF @SerialNo IS NULL
                THROW 54460, N'Articolul e urmărit pe serie: citiți seria.', 1;
            THROW 54461, N'Seria nu există în evidența firmei; o serie nouă intră în stoc printr-un document de intrare.', 1;
        END;
        IF @Qty * @Factor NOT IN (0, 1)
            THROW 54104, N'O serie se numără cu cantitatea 1.', 1;
        DECLARE @SerialWarehouse int, @SerialStatus tinyint;
        SELECT @SerialWarehouse = WarehouseId, @SerialStatus = Status, @LotId = LotId FROM inv.Serial
        WHERE Id = @SerialId AND CompanyId = @CompanyId AND ItemVariantId = @ItemVariantId;
        IF @SerialStatus IS NULL
            THROW 54461, N'Seria nu este a acestui articol, în evidența firmei.', 1;
        IF @Qty > 0 AND EXISTS (SELECT 1 FROM inv.InventoryCountLine
                                WHERE InventoryCountId = @InventoryCountId AND SerialId = @SerialId AND Round = @Round AND QtyBase > 0)
            THROW 54660, N'Seria a fost deja numărată în această rundă.', 1;
        IF @Qty > 0 AND (@SerialStatus <> 1 OR ISNULL(@SerialWarehouse, 0) <> @WarehouseId)
            SELECT @Foreign = 1, @ForeignWarehouseId = @SerialWarehouse;
    END
    ELSE IF @Tracking IN (1, 2)
    BEGIN
        IF @LotId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM inv.Lot WHERE Id = @LotId AND ItemVariantId = @ItemVariantId AND CompanyId = @CompanyId)
            THROW 54454, N'Lotul nu este al acestui articol.', 1;
        IF @LotId IS NULL AND @LotCode IS NOT NULL
        BEGIN
            DECLARE @KnownLot int, @KnownExpiry date;
            SELECT TOP (1) @KnownLot = Id, @KnownExpiry = ExpiryDate FROM inv.Lot
            WHERE CompanyId = @CompanyId AND ItemVariantId = @ItemVariantId AND LotCode = @LotCode
            ORDER BY CASE WHEN ISNULL(ExpiryDate, '19000101') = ISNULL(@ExpiryDate, ISNULL(ExpiryDate, '19000101')) THEN 0 ELSE 1 END, Id;
            IF @KnownLot IS NOT NULL AND (@ExpiryDate IS NULL OR ISNULL(@KnownExpiry, '19000101') = @ExpiryDate)
                SET @LotId = @KnownLot;
            ELSE IF @KnownLot IS NOT NULL AND @ConfirmNewExpiry = 0
            BEGIN
                DECLARE @ExpiryMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Lotul ', @LotCode, N' are în evidență termenul ', CONVERT(nvarchar(10), @KnownExpiry, 104),
                    N'; confirmați termenul ', CONVERT(nvarchar(10), @ExpiryDate, 104), N' ca lot nou.'));
                THROW 54661, @ExpiryMessage, 1;
            END
            ELSE
                SELECT @NewLotCode = @LotCode, @NewExpiry = @ExpiryDate;
        END;
        IF @LotId IS NULL AND @NewLotCode IS NULL
        BEGIN
            SET @LotId = (SELECT TOP (1) Id FROM inv.Lot WHERE CompanyId = @CompanyId AND ItemVariantId = @ItemVariantId AND IsTechnical = 1);
            IF @LotId IS NULL
                SET @NewLotCode = N'NEIDENTIFICAT';
        END;
    END
    ELSE
        SELECT @LotId = NULL, @SerialId = NULL;

    INSERT INTO inv.InventoryCountLine (InventoryCountId, InventoryListId, ClientLineId, Round, ItemVariantId, LotId, NewLotCode, NewExpiryDate, SerialId, BinCode,
        UomId, Qty, UomFactor, QtyBase, IsZeroConfirmed, IsForeignSerial, ForeignWarehouseId, CountedBy)
    VALUES (@InventoryCountId, @ListId, @ClientLineId, @Round, @ItemVariantId, @LotId, @NewLotCode, @NewExpiry, @SerialId, @BinCode,
        @UomId, @Qty, @Factor, ROUND(@Qty * @Factor, 6), @IsZeroConfirmed, @Foreign, @ForeignWarehouseId, @UserId);

    SELECT Id, InventoryListId, Round, ItemVariantId, LotId, NewLotCode, NewExpiryDate, SerialId, QtyBase, IsZeroConfirmed, IsForeignSerial,
        CAST(0 AS bit) AS Replayed
    FROM inv.InventoryCountLine WHERE Id = SCOPE_IDENTITY();
END;
