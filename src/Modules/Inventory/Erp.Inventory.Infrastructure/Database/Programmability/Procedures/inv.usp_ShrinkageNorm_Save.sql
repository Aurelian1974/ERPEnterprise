CREATE OR ALTER PROCEDURE inv.usp_ShrinkageNorm_Save
    @CompanyId      int,
    @Id             int = NULL,
    @ItemGroupId    int = NULL,
    @ItemId         int = NULL,
    @WarehouseKind  tinyint = NULL,
    @Percent        decimal(7,4),
    @Base           tinyint,
    @LegalReference nvarchar(400) = NULL,
    @ValidFrom      date,
    @ValidTo        date = NULL,
    @RowVersion     binary(8) = NULL,
    @UserId         int
AS
BEGIN
    -- O norma de perisabilitate (02.05, S6 3.5): pe articol sau pe grupa, optional pe tipul gestiunii, cu valabilitate. Aceeasi tinta, tip de
    -- gestiune si data de inceput exista deja: 54667. Articolul sau grupa nu exista: 54018.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF (@ItemId IS NULL AND @ItemGroupId IS NULL) OR (@ItemId IS NOT NULL AND @ItemGroupId IS NOT NULL)
       OR (@ItemId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Item WHERE Id = @ItemId))
       OR (@ItemGroupId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.ItemGroup WHERE Id = @ItemGroupId))
        THROW 54018, N'Norma se definește pe un articol sau pe o grupă de articole existentă.', 1;
    IF EXISTS (SELECT 1 FROM inv.ShrinkageNorm WITH (UPDLOCK, HOLDLOCK)
               WHERE CompanyId = @CompanyId AND GroupKey = ISNULL(@ItemGroupId, 0) AND ItemKey = ISNULL(@ItemId, 0)
                 AND WarehouseKindKey = ISNULL(@WarehouseKind, 0) AND ValidFrom = @ValidFrom AND (@Id IS NULL OR Id <> @Id))
        THROW 54667, N'Există deja o normă pentru aceeași țintă, același tip de gestiune și aceeași dată de început.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO inv.ShrinkageNorm (CompanyId, ItemGroupId, ItemId, WarehouseKind, [Percent], Base, LegalReference, ValidFrom, ValidTo, CreatedBy)
        VALUES (@CompanyId, @ItemGroupId, @ItemId, @WarehouseKind, @Percent, @Base, @LegalReference, @ValidFrom, @ValidTo, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Version binary(8) = (SELECT RowVersion FROM inv.ShrinkageNorm WITH (UPDLOCK, ROWLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
        IF @Version IS NULL
            THROW 54018, N'Norma nu există în firma curentă.', 1;
        IF @Version <> @RowVersion
            THROW 54014, N'Norma a fost modificată de alt utilizator; reîncărcați datele.', 1;
        UPDATE inv.ShrinkageNorm
        SET ItemGroupId = @ItemGroupId, ItemId = @ItemId, WarehouseKind = @WarehouseKind, [Percent] = @Percent, Base = @Base, LegalReference = @LegalReference,
            ValidFrom = @ValidFrom, ValidTo = @ValidTo, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
    END;

    SELECT Id, RowVersion FROM inv.ShrinkageNorm WHERE Id = @Id;
END;
