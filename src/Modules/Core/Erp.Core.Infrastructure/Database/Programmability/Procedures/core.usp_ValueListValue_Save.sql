CREATE OR ALTER PROCEDURE core.usp_ValueListValue_Save
    @Id          int = NULL,
    @ValueListId int,
    @GroupId     int = NULL,
    @Code        nvarchar(30),
    @Name        nvarchar(120),
    @ColorHex    char(7) = NULL,
    @SortOrder   int,
    @IsActive    bit,
    @RowVersion  binary(8) = NULL,
    @UserId      int
AS
BEGIN
    -- Valoarea unei liste (02.01, 3.3.1): cod unic in lista (50076), grupa din aceeasi lista. O valoare nu se sterge, se dezactiveaza.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.ValueList WHERE Id = @ValueListId)
        THROW 50027, N'Lista de valori nu există.', 1;
    IF @GroupId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.ValueListGroup WHERE Id = @GroupId AND ValueListId = @ValueListId)
        THROW 50021, N'Grupa aleasă nu există în această listă.', 1;
    IF EXISTS (SELECT 1 FROM core.ValueListValue WITH (UPDLOCK, HOLDLOCK) WHERE ValueListId = @ValueListId AND CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
        THROW 50076, N'Codul valorii există deja în listă.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO core.ValueListValue (ValueListId, GroupId, Code, Name, ColorHex, SortOrder, IsActive, CreatedBy)
        VALUES (@ValueListId, @GroupId, @Code, @Name, @ColorHex, @SortOrder, @IsActive, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        UPDATE core.ValueListValue SET GroupId = @GroupId, Code = @Code, Name = @Name, ColorHex = @ColorHex, SortOrder = @SortOrder, IsActive = @IsActive,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id AND ValueListId = @ValueListId AND RowVersion = @RowVersion;
        IF @@ROWCOUNT = 0
        BEGIN
            IF NOT EXISTS (SELECT 1 FROM core.ValueListValue WHERE Id = @Id AND ValueListId = @ValueListId)
                THROW 50027, N'Valoarea nu există în această listă.', 1;
            THROW 50077, N'Valoarea a fost modificată de alt utilizator; reîncărcați datele.', 1;
        END;
    END;

    SELECT Id, RowVersion FROM core.ValueListValue WHERE Id = @Id;
END;
