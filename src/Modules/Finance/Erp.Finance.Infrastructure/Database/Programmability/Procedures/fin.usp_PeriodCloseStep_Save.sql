CREATE OR ALTER PROCEDURE fin.usp_PeriodCloseStep_Save
    @Code         varchar(40),
    @Name         nvarchar(200),
    @Description  nvarchar(500),
    @SortOrder    int,
    @IsActive     bit,
    @RowVersion   binary(8) = NULL,
    @UserId       int
AS
BEGIN
    -- Un pas al listei de verificari (C3 3.3; Fin 1.25): pasul propriu nou (fara @RowVersion; codul nu trebuie sa existe, 51919) sau modificat;
    -- la pasii livrati se schimba numai activarea (care pasi livrati se pot opri hotaraste aplicatia). Concurenta optimista (51917).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @RowVersion IS NULL
    BEGIN
        IF EXISTS (SELECT 1 FROM fin.PeriodCloseStepDefinition WITH (UPDLOCK, HOLDLOCK) WHERE Code = @Code)
            THROW 51919, N'Există deja un pas cu acest cod.', 1;
        INSERT INTO fin.PeriodCloseStepDefinition (Code, Name, Description, SortOrder, IsSystem, IsActive, CreatedBy)
        VALUES (@Code, @Name, @Description, @SortOrder, 0, @IsActive, @UserId);
        RETURN;
    END;

    UPDATE fin.PeriodCloseStepDefinition
    SET Name = CASE WHEN IsSystem = 1 THEN Name ELSE @Name END,
        Description = CASE WHEN IsSystem = 1 THEN Description ELSE @Description END,
        SortOrder = CASE WHEN IsSystem = 1 THEN SortOrder ELSE @SortOrder END,
        IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Code = @Code AND RowVersion = @RowVersion;
    IF @@ROWCOUNT = 0
        THROW 51917, N'Pasul nu există sau a fost modificat între timp.', 1;
END;
