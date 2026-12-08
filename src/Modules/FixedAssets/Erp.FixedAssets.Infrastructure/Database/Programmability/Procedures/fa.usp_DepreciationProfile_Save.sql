CREATE OR ALTER PROCEDURE fa.usp_DepreciationProfile_Save
    @Id                      int = NULL,
    @Code                    varchar(20),
    @Name                    nvarchar(100),
    @Method                  tinyint,
    @DegressiveCoefficients  nvarchar(100),
    @AcceleratedFirstYearPct decimal(5,2),
    @SwitchToLinear          bit,
    @StartConvention         tinyint,
    @StopConvention          tinyint,
    @RoundingMode            tinyint,
    @UnitsBasis              nvarchar(50),
    @AllowedBooks            tinyint,
    @DefaultLifeMonths       smallint,
    @IsActive                bit,
    @RowVersion              binary(8) = NULL,
    @UserId                  int
AS
BEGIN
    -- Profil propriu nou sau modificat (02.15 M1 3.6). Livratele nu se modifica (65008), doar se copiaza; codul e unic fara majuscule (65017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF EXISTS (SELECT 1 FROM fa.DepreciationProfile WITH (UPDLOCK, HOLDLOCK) WHERE CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
        THROW 65017, N'Există deja un profil cu acest cod.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO fa.DepreciationProfile (Code, Name, Method, DegressiveCoefficients, AcceleratedFirstYearPct, SwitchToLinear, StartConvention,
            StopConvention, RoundingMode, UnitsBasis, AllowedBooks, DefaultLifeMonths, IsSystem, IsActive, CreatedBy)
        VALUES (@Code, @Name, @Method, @DegressiveCoefficients, @AcceleratedFirstYearPct, @SwitchToLinear, @StartConvention, @StopConvention,
            @RoundingMode, @UnitsBasis, @AllowedBooks, @DefaultLifeMonths, 0, @IsActive, @UserId);
        SET @Id = CAST(SCOPE_IDENTITY() AS int);
    END
    ELSE
    BEGIN
        DECLARE @Current binary(8), @IsSystem bit;
        SELECT @Current = RowVersion, @IsSystem = IsSystem FROM fa.DepreciationProfile WITH (UPDLOCK, ROWLOCK) WHERE Id = @Id;
        IF @Current IS NULL
            THROW 65015, N'Profilul de amortizare nu există.', 1;
        IF @IsSystem = 1
            THROW 65008, N'Profilurile livrate nu se modifică; copiați profilul și modificați copia.', 1;
        IF @Current <> @RowVersion
            THROW 65016, N'Profilul a fost modificat de alt utilizator.', 1;

        UPDATE fa.DepreciationProfile
        SET Code = @Code, Name = @Name, Method = @Method, DegressiveCoefficients = @DegressiveCoefficients,
            AcceleratedFirstYearPct = @AcceleratedFirstYearPct, SwitchToLinear = @SwitchToLinear, StartConvention = @StartConvention,
            StopConvention = @StopConvention, RoundingMode = @RoundingMode, UnitsBasis = @UnitsBasis, AllowedBooks = @AllowedBooks,
            DefaultLifeMonths = @DefaultLifeMonths, IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
    END;

    SELECT Id, RowVersion FROM fa.DepreciationProfile WHERE Id = @Id;
END;
