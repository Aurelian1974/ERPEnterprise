CREATE OR ALTER PROCEDURE inv.usp_InventoryCount_Cancel
    @CompanyId  int,
    @Id         bigint,
    @RowVersion binary(8),
    @Reason     nvarchar(400),
    @UserId     int
AS
BEGIN
    -- Anularea inventarului (02.05, S6 3.8): pana la starea 4 (diferente stabilite), fara miscari; deblocheaza gestiunea blocata de inventar.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Version binary(8), @WarehouseId int, @Number nvarchar(40);
    SELECT @Status = Status, @Version = RowVersion, @WarehouseId = WarehouseId, @Number = Number
    FROM inv.InventoryCount WITH (UPDLOCK, ROWLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 54018, N'Inventarul nu există în firma curentă.', 1;
    IF @Version <> @RowVersion
        THROW 54014, N'Inventarul a fost modificat de alt utilizator; reîncărcați datele.', 1;
    IF @Status NOT IN (1, 2, 3, 4)
        THROW 54653, N'Inventarul finalizat sau anulat nu se mai anulează.', 1;

    IF EXISTS (SELECT 1 FROM inv.Warehouse WHERE Id = @WarehouseId AND IsBlocked = 1 AND BlockReason = CONCAT(N'Inventar ', @Number))
    BEGIN
        DECLARE @Ignored TABLE (Id int, RowVersion binary(8), DimensionValueId int, IsActive bit);
        INSERT INTO @Ignored EXEC inv.usp_Warehouse_SetBlocked @CompanyId = @CompanyId, @Id = @WarehouseId, @IsBlocked = 0, @RowVersion = NULL,
            @UserId = @UserId;
    END;

    UPDATE inv.InventoryCount
    SET Status = 6, Notes = LEFT(CONCAT(Notes, CASE WHEN Notes IS NULL THEN N'' ELSE N' · ' END, N'Anulat: ', @Reason), 1000), ModifiedAt = SYSUTCDATETIME(),
        ModifiedBy = @UserId
    WHERE Id = @Id;
    UPDATE inv.WarehouseHandover SET InventoryCountId = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE InventoryCountId = @Id;

    SELECT Id, Number, RowVersion FROM inv.InventoryCount WHERE Id = @Id;
END;
