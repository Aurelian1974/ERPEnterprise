CREATE OR ALTER PROCEDURE fa.usp_LabelFormat_Save
    @Id          int = NULL,
    @Code        varchar(20),
    @Name        nvarchar(100),
    @Symbology   varchar(20),
    @WidthMm     decimal(6,2),
    @HeightMm    decimal(6,2),
    @Fields      varchar(200),
    @Material    tinyint,
    @IsActive    bit,
    @RowVersion  binary(8) = NULL,
    @UserId      int
AS
BEGIN
    -- Formatele de eticheta (02.15 M1 3.10, M2 3.10; pasul M7.7b): adaugarea si modificarea formatelor proprii; formatele livrate (IsSystem) se pot
    -- doar activa sau dezactiva (65008). 65017 codul exista, 65015 formatul nu exista, 65016 versiunea.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF EXISTS (SELECT 1 FROM fa.LabelFormat WHERE CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
        THROW 65017, N'Există deja un format de etichetă cu acest cod.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO fa.LabelFormat (Code, Name, Symbology, WidthMm, HeightMm, Fields, Material, IsActive, CreatedBy)
        VALUES (@Code, @Name, @Symbology, @WidthMm, @HeightMm, @Fields, @Material, @IsActive, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Current binary(8), @IsSystem bit, @Same bit;
        SELECT @Current = RowVersion, @IsSystem = IsSystem,
               @Same = CASE WHEN Code = @Code AND Name = @Name AND Symbology = @Symbology AND WidthMm = @WidthMm AND HeightMm = @HeightMm
                             AND Fields = @Fields AND Material = @Material THEN 1 ELSE 0 END
        FROM fa.LabelFormat WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id;
        IF @Current IS NULL
            THROW 65015, N'Formatul de etichetă nu există.', 1;
        IF @Current <> @RowVersion
            THROW 65016, N'Formatul de etichetă a fost modificat de alt utilizator.', 1;
        IF @IsSystem = 1 AND @Same = 0
            THROW 65008, N'Formatele de etichetă livrate nu se modifică (se pot doar dezactiva); adăugați un format propriu.', 1;

        UPDATE fa.LabelFormat
        SET Code = @Code, Name = @Name, Symbology = @Symbology, WidthMm = @WidthMm, HeightMm = @HeightMm, Fields = @Fields, Material = @Material,
            IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
    END;

    SELECT Id, RowVersion FROM fa.LabelFormat WHERE Id = @Id;
END;
