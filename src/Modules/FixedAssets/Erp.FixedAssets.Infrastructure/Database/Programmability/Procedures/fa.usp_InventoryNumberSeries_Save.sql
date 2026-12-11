CREATE OR ALTER PROCEDURE fa.usp_InventoryNumberSeries_Save
    @CompanyId   int,
    @Id          int = NULL,
    @Kind        tinyint,
    @Prefix      nvarchar(20),
    @NextNumber  bigint,
    @Padding     tinyint,
    @IsDefault   bit,
    @IsActive    bit,
    @RowVersion  binary(8) = NULL,
    @UserId      int
AS
BEGIN
    -- Seriile numerelor de inventar ale firmei (02.15 M1 3.10; pasul M7.7b): 1 mijloace fixe, 2 obiecte de inventar. Felul seriei nu se schimba;
    -- numarul urmator nu scade (65018: numerele date ar putea reveni); seria implicita a felului e una singura (alegerea ei o scoate pe cea veche),
    -- iar seria implicita ramane activa. 65017 prefixul exista, 65015 seria nu exista, 65016 versiunea.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF EXISTS (SELECT 1 FROM fa.InventoryNumberSeries WHERE CompanyId = @CompanyId AND Kind = @Kind AND PrefixKey = UPPER(@Prefix) AND (@Id IS NULL OR Id <> @Id))
        THROW 65017, N'Există deja o serie cu acest prefix.', 1;

    IF @Id IS NOT NULL
    BEGIN
        DECLARE @Current binary(8), @CurrentKind tinyint, @CurrentNext bigint;
        SELECT @Current = RowVersion, @CurrentKind = Kind, @CurrentNext = NextNumber
        FROM fa.InventoryNumberSeries WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Current IS NULL
            THROW 65015, N'Seria numerelor de inventar nu există.', 1;
        IF @Current <> @RowVersion
            THROW 65016, N'Seria a fost modificată de alt utilizator.', 1;
        IF @NextNumber < @CurrentNext
            THROW 65018, N'Numărul următor al seriei nu poate scădea: numerele deja date s-ar repeta.', 1;
        SET @Kind = @CurrentKind;
    END;

    IF @IsDefault = 1
        UPDATE fa.InventoryNumberSeries SET IsDefault = 0, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE CompanyId = @CompanyId AND Kind = @Kind AND IsDefault = 1 AND (@Id IS NULL OR Id <> @Id);

    IF @Id IS NULL
    BEGIN
        INSERT INTO fa.InventoryNumberSeries (CompanyId, Kind, Prefix, NextNumber, Padding, IsDefault, IsActive, CreatedBy)
        VALUES (@CompanyId, @Kind, @Prefix, @NextNumber, @Padding, @IsDefault, CASE WHEN @IsDefault = 1 THEN 1 ELSE @IsActive END, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
        UPDATE fa.InventoryNumberSeries
        SET Prefix = @Prefix, NextNumber = @NextNumber, Padding = @Padding, IsDefault = @IsDefault,
            IsActive = CASE WHEN @IsDefault = 1 THEN 1 ELSE @IsActive END, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;

    SELECT Id, RowVersion FROM fa.InventoryNumberSeries WHERE Id = @Id;
END;
