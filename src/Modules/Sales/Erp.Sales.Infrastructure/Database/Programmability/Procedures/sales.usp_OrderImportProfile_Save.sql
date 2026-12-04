CREATE OR ALTER PROCEDURE sales.usp_OrderImportProfile_Save
    @CompanyId        int,
    @Id               int = NULL,
    @Code             nvarchar(20),
    @Name             nvarchar(100),
    @PartnerId        int = NULL,
    @Delimiter        nchar(1),
    @HasHeader        bit,
    @DecimalSeparator nchar(1),
    @DateFormat       nvarchar(20),
    @ColumnsJson      nvarchar(max),
    @IsActive         bit,
    @RowVersion       binary(8) = NULL,
    @UserId           int
AS
BEGIN
    -- Profilul CSV al importului (V3 3.10). Cod duplicat (52021); coloanele nu sunt JSON (52225). Lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF ISJSON(@ColumnsJson) = 0
        THROW 52225, N'Coloanele profilului nu sunt valide.', 1;

    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM sales.OrderImportProfile WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND Code = @Code AND (@Id IS NULL OR Id <> @Id))
        THROW 52021, N'Există deja un profil cu acest cod.', 1;
    IF @Id IS NULL
    BEGIN
        INSERT INTO sales.OrderImportProfile (CompanyId, Code, Name, PartnerId, Delimiter, HasHeader, DecimalSeparator, DateFormat, ColumnsJson, IsActive, CreatedBy)
        VALUES (@CompanyId, @Code, @Name, @PartnerId, @Delimiter, @HasHeader, @DecimalSeparator, @DateFormat, @ColumnsJson, @IsActive, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Current binary(8) = (SELECT RowVersion FROM sales.OrderImportProfile WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
        IF @Current IS NULL
            THROW 52020, N'Profilul nu există în firmă.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 52017, N'Profilul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
        UPDATE sales.OrderImportProfile SET Code = @Code, Name = @Name, PartnerId = @PartnerId, Delimiter = @Delimiter, HasHeader = @HasHeader,
            DecimalSeparator = @DecimalSeparator, DateFormat = @DateFormat, ColumnsJson = @ColumnsJson, IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(),
            ModifiedBy = @UserId
        WHERE Id = @Id;
    END;
    COMMIT;
    SELECT Id, RowVersion FROM sales.OrderImportProfile WHERE Id = @Id;
END;
