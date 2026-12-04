CREATE OR ALTER PROCEDURE sales.usp_Vehicle_Save
    @CompanyId        int,
    @Id               int = NULL,
    @PlateNo          nvarchar(15),
    @Name             nvarchar(100) = NULL,
    @CapacityKg       decimal(19,3) = NULL,
    @CapacityM3       decimal(19,3) = NULL,
    @DefaultTrailerNo nvarchar(15) = NULL,
    @StrictCapacity   bit,
    @IsActive         bit,
    @RowVersion       binary(8) = NULL,
    @UserId           int
AS
BEGIN
    -- Vehiculul firmei (02.03, V4 3.4): numarul de inmatriculare e unic in firma, fara spatii, liniute si diferente de litere (52021, V4-A13); capacitatile
    -- sunt pozitive (52019). Lipsa (52020); versiune diferita (52017). Intoarce Id si RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NULLIF(LTRIM(RTRIM(@PlateNo)), N'') IS NULL OR ISNULL(@CapacityKg, 1) <= 0 OR ISNULL(@CapacityM3, 1) <= 0
        THROW 52019, N'Vehiculul are nevoie de numărul de înmatriculare, iar capacitățile sunt pozitive.', 1;

    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM sales.Vehicle WITH (UPDLOCK, HOLDLOCK)
               WHERE CompanyId = @CompanyId AND PlateNoKey = UPPER(REPLACE(REPLACE(@PlateNo, N' ', N''), N'-', N'')) AND Id <> ISNULL(@Id, 0))
        THROW 52021, N'Există deja un vehicul cu acest număr de înmatriculare.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO sales.Vehicle (CompanyId, PlateNo, Name, CapacityKg, CapacityM3, DefaultTrailerNo, StrictCapacity, IsActive, CreatedBy)
        VALUES (@CompanyId, UPPER(LTRIM(RTRIM(@PlateNo))), @Name, @CapacityKg, @CapacityM3, UPPER(@DefaultTrailerNo), @StrictCapacity, @IsActive, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        UPDATE sales.Vehicle SET PlateNo = UPPER(LTRIM(RTRIM(@PlateNo))), Name = @Name, CapacityKg = @CapacityKg, CapacityM3 = @CapacityM3,
            DefaultTrailerNo = UPPER(@DefaultTrailerNo), StrictCapacity = @StrictCapacity, IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(),
            ModifiedBy = @UserId
        WHERE Id = @Id AND CompanyId = @CompanyId AND RowVersion = @RowVersion;
        IF @@ROWCOUNT = 0
        BEGIN
            IF NOT EXISTS (SELECT 1 FROM sales.Vehicle WHERE Id = @Id AND CompanyId = @CompanyId)
                THROW 52020, N'Vehiculul nu există în firmă.', 1;
            THROW 52017, N'Vehiculul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
        END;
    END;
    COMMIT;
    SELECT Id, RowVersion FROM sales.Vehicle WHERE Id = @Id;
END;
