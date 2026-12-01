CREATE OR ALTER PROCEDURE inv.usp_InventoryCount_Save
    @CompanyId    int,
    @Id           bigint = NULL,
    @WarehouseId  int,
    @DepotId      int = NULL,
    @CountType    tinyint,
    @ScopeKind    tinyint,
    @FreezeMode   tinyint = NULL,
    @IsBlind      bit = NULL,
    @DecisionNo   nvarchar(40) = NULL,
    @DecisionDate date = NULL,
    @HandoverId   int = NULL,
    @Notes        nvarchar(1000) = NULL,
    @Scope        inv.tt_InventoryScope READONLY,
    @RowVersion   binary(8) = NULL,
    @UserId       int
AS
BEGIN
    -- Ciorna inventarului (02.05, S6 3.1): antetul si perimetrul. Numarul INV-{cod gestiune} {nnnn} se da la creare, pe gestiune. Modul de blocare
    -- si numararea oarba se iau din gestiune si din setari daca lipsesc; inventarul anterior al gestiunii se propune automat. Gestiune de tranzit
    -- sau inactiva: 54652; inventarul nu mai e ciorna: 54653; selectia goala sau ceruta de tipurile 1 si 3: 54652; versiune: 54014.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Code nvarchar(20), @Kind tinyint, @Active bit, @WarehouseFreeze tinyint;
    SELECT @Code = Code, @Kind = Kind, @Active = IsActive, @WarehouseFreeze = CountFreezeMode
    FROM inv.Warehouse WITH (UPDLOCK, ROWLOCK) WHERE Id = @WarehouseId AND CompanyId = @CompanyId;
    IF @Code IS NULL OR @Kind = 3 OR @Active = 0
        THROW 54652, N'Inventarul se face pe o gestiune activă a firmei, nu pe tranzit.', 1;
    IF @ScopeKind = 2 AND (@CountType IN (1, 3) OR NOT EXISTS (SELECT 1 FROM @Scope))
        THROW 54652, N'Inventarul anual și cel de predare cuprind toată gestiunea; selecția cere cel puțin o grupă sau un articol.', 1;
    IF @HandoverId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM inv.WarehouseHandover WHERE Id = @HandoverId AND WarehouseId = @WarehouseId)
        THROW 54018, N'Predarea nu este a acestei gestiuni.', 1;

    DECLARE @SettingsFreeze tinyint, @SettingsBlind bit;
    SELECT @SettingsFreeze = CountFreezeMode, @SettingsBlind = CountBlind FROM inv.StockSettings WHERE CompanyId = @CompanyId;
    SET @FreezeMode = COALESCE(@FreezeMode, @WarehouseFreeze, @SettingsFreeze, 1);
    IF @CountType = 3
        SET @FreezeMode = 1;
    SET @IsBlind = COALESCE(@IsBlind, @SettingsBlind, 1);

    IF @Id IS NULL
    BEGIN
        DECLARE @Next int = ISNULL((SELECT COUNT(*) FROM inv.InventoryCount WHERE CompanyId = @CompanyId AND WarehouseId = @WarehouseId), 0) + 1;
        DECLARE @Number nvarchar(40) = CONCAT(N'INV-', @Code, N' ', RIGHT(CONCAT(N'0000', @Next), CASE WHEN @Next > 9999 THEN LEN(@Next) ELSE 4 END));
        INSERT INTO inv.InventoryCount (CompanyId, WarehouseId, DepotId, Number, CountType, ScopeKind, FreezeMode, IsBlind, DecisionNo, DecisionDate, HandoverId,
            PreviousCountId, Notes, CreatedBy)
        VALUES (@CompanyId, @WarehouseId, @DepotId, @Number, @CountType, @ScopeKind, @FreezeMode, @IsBlind, @DecisionNo, @DecisionDate, @HandoverId,
            (SELECT TOP (1) Id FROM inv.InventoryCount WHERE WarehouseId = @WarehouseId AND Status = 5 ORDER BY ReferenceAt DESC, Id DESC), @Notes, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Status tinyint, @Version binary(8);
        SELECT @Status = Status, @Version = RowVersion FROM inv.InventoryCount WITH (UPDLOCK, ROWLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 54018, N'Inventarul nu există în firma curentă.', 1;
        IF @Status <> 1
            THROW 54653, N'Inventarul a pornit; antetul și perimetrul nu se mai modifică.', 1;
        IF @Version <> @RowVersion
            THROW 54014, N'Inventarul a fost modificat de alt utilizator; reîncărcați datele.', 1;
        UPDATE inv.InventoryCount
        SET WarehouseId = @WarehouseId, DepotId = @DepotId, CountType = @CountType, ScopeKind = @ScopeKind, FreezeMode = @FreezeMode, IsBlind = @IsBlind,
            DecisionNo = @DecisionNo, DecisionDate = @DecisionDate, HandoverId = @HandoverId, Notes = @Notes, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
        DELETE FROM inv.InventoryCountScope WHERE InventoryCountId = @Id;
    END;

    IF @ScopeKind = 2
        INSERT INTO inv.InventoryCountScope (InventoryCountId, ItemGroupId, ItemVariantId, BinPrefix)
        SELECT @Id, ItemGroupId, ItemVariantId, BinPrefix FROM @Scope;

    IF @HandoverId IS NOT NULL
        UPDATE inv.WarehouseHandover SET InventoryCountId = @Id, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @HandoverId;

    SELECT Id, Number, RowVersion FROM inv.InventoryCount WHERE Id = @Id;
END;
