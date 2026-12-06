CREATE OR ALTER PROCEDURE core.usp_ItemAttributeDefinition_Save
    @Id                  int = NULL,
    @Code                nvarchar(30),
    @Name                nvarchar(120),
    @DataType            tinyint,
    @ValueListId         int = NULL,
    @MeasureSystemListId int = NULL,
    @UomId               int = NULL,
    @SortOrder           int,
    @IsActive            bit,
    @RowVersion          binary(8) = NULL,
    @UserId              int
AS
BEGIN
    -- Definitia unui atribut (02.01, 3.3.1): 1 numar (cu UM si sistem de masura optional), 2 text, 3 lista (lista de valori obligatorie). Tipul nu se schimba dupa
    -- prima utilizare (50079). Un atribut folosit de o familie activa nu se dezactiveaza (50010).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @DataType NOT IN (1, 2, 3) OR (@DataType = 3 AND @ValueListId IS NULL) OR (@DataType <> 3 AND @ValueListId IS NOT NULL)
       OR (@DataType <> 1 AND (@MeasureSystemListId IS NOT NULL OR @UomId IS NOT NULL))
        THROW 50021, N'Tipul atributului nu se potrivește cu lista, UM sau sistemul de măsură alese.', 1;
    IF @ValueListId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.ValueList WHERE Id = @ValueListId AND (IsActive = 1 OR EXISTS (SELECT 1 FROM core.ItemAttributeDefinition WHERE Id = @Id AND ValueListId = @ValueListId)))
        THROW 50021, N'Lista de valori aleasă nu există sau este inactivă.', 1;
    IF @MeasureSystemListId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.ValueList WHERE Id = @MeasureSystemListId)
        THROW 50021, N'Lista sistemelor de măsură nu există.', 1;
    IF @UomId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.UnitOfMeasure WHERE Id = @UomId)
        THROW 50021, N'Unitatea de măsură nu există.', 1;
    IF EXISTS (SELECT 1 FROM core.ItemAttributeDefinition WITH (UPDLOCK, HOLDLOCK) WHERE CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
        THROW 50076, N'Codul atributului există deja.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO core.ItemAttributeDefinition (Code, Name, DataType, ValueListId, MeasureSystemListId, UomId, SortOrder, IsActive, CreatedBy)
        VALUES (@Code, @Name, @DataType, @ValueListId, @MeasureSystemListId, @UomId, @SortOrder, @IsActive, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @OldType tinyint, @OldList int;
        SELECT @OldType = DataType, @OldList = ValueListId FROM core.ItemAttributeDefinition WHERE Id = @Id;
        IF @OldType IS NULL
            THROW 50027, N'Atributul nu există.', 1;
        IF (@OldType <> @DataType OR ISNULL(@OldList, 0) <> ISNULL(@ValueListId, 0))
           AND (EXISTS (SELECT 1 FROM core.ItemAttribute WHERE AttributeId = @Id)
                OR EXISTS (SELECT 1 FROM core.ItemFamily WHERE @Id IN (Axis1AttributeId, Axis2AttributeId, Axis3AttributeId))
                OR EXISTS (SELECT 1 FROM core.ItemFamilyAttribute WHERE AttributeId = @Id))
            THROW 50079, N'Atributul e folosit; tipul și lista de valori nu se mai schimbă.', 1;
        IF @IsActive = 0 AND (EXISTS (SELECT 1 FROM core.ItemFamily WHERE IsActive = 1 AND @Id IN (Axis1AttributeId, Axis2AttributeId, Axis3AttributeId))
                              OR EXISTS (SELECT 1 FROM core.ItemFamilyAttribute AS fa JOIN core.ItemFamily AS f ON f.Id = fa.ItemFamilyId WHERE fa.AttributeId = @Id AND f.IsActive = 1))
            THROW 50010, N'Atributul e folosit de familii active.', 1;

        UPDATE core.ItemAttributeDefinition SET Code = @Code, Name = @Name, DataType = @DataType, ValueListId = @ValueListId, MeasureSystemListId = @MeasureSystemListId,
            UomId = @UomId, SortOrder = @SortOrder, IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id AND RowVersion = @RowVersion;
        IF @@ROWCOUNT = 0
            THROW 50077, N'Atributul a fost modificat de alt utilizator; reîncărcați datele.', 1;
    END;

    SELECT Id, RowVersion FROM core.ItemAttributeDefinition WHERE Id = @Id;
END;
