CREATE OR ALTER PROCEDURE sales.usp_ETransportRule_Save
    @CompanyId        int,
    @Id               int = NULL,
    @Code             nvarchar(20),
    @Name             nvarchar(150),
    @Scope            tinyint,
    @CnCodePrefixes   nvarchar(max) = NULL,
    @MinGrossWeightKg decimal(19,3),
    @MinValueRon      decimal(19,4),
    @ThresholdBasis   tinyint,
    @ValidFrom        date,
    @ValidTo          date = NULL,
    @IsActive         bit,
    @RowVersion       binary(8) = NULL,
    @UserId           int
AS
BEGIN
    -- Regula e-Transport a firmei (02.03, V4 3.7). Regula livrata (IsSystem) se poate doar activa sau dezactiva (52014); codul e unic in firma (52021);
    -- valorile sunt valide (52019). Lipsa (52020); versiune (52017). Intoarce Id si RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NULLIF(LTRIM(RTRIM(@Code)), N'') IS NULL OR NULLIF(LTRIM(RTRIM(@Name)), N'') IS NULL OR @Scope NOT IN (1, 2, 3) OR @ThresholdBasis NOT IN (1, 2)
       OR @MinGrossWeightKg < 0 OR @MinValueRon < 0 OR (@ValidTo IS NOT NULL AND @ValidTo < @ValidFrom)
        THROW 52019, N'Regula e-Transport nu e validă: codul, denumirea, domeniul, pragurile nenegative și intervalul de valabilitate.', 1;

    BEGIN TRANSACTION;
    IF @Id IS NOT NULL
    BEGIN
        DECLARE @IsSystem bit, @Current binary(8), @Owner int;
        SELECT @IsSystem = IsSystem, @Current = RowVersion, @Owner = CompanyId FROM sales.ETransportRule WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id;
        IF @IsSystem IS NULL OR (@Owner IS NOT NULL AND @Owner <> @CompanyId)
            THROW 52020, N'Regula e-Transport nu există.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 52017, N'Regula a fost schimbată de alt utilizator; reîncărcați datele.', 1;
        IF @IsSystem = 1
        BEGIN
            IF EXISTS (SELECT 1 FROM sales.ETransportRule WHERE Id = @Id AND (CodeKey <> UPPER(@Code) OR Scope <> @Scope
                       OR ISNULL(CnCodePrefixes, N'') <> ISNULL(@CnCodePrefixes, N'') OR MinGrossWeightKg <> @MinGrossWeightKg OR MinValueRon <> @MinValueRon
                       OR ThresholdBasis <> @ThresholdBasis OR ValidFrom <> @ValidFrom OR ISNULL(ValidTo, '99991231') <> ISNULL(@ValidTo, '99991231')))
                THROW 52014, N'Regula livrată se poate doar activa sau dezactiva; adăugați o regulă proprie pentru alte praguri.', 1;
            UPDATE sales.ETransportRule SET IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
        END
        ELSE
            UPDATE sales.ETransportRule SET Code = @Code, Name = @Name, Scope = @Scope, CnCodePrefixes = NULLIF(@CnCodePrefixes, N''),
                MinGrossWeightKg = @MinGrossWeightKg, MinValueRon = @MinValueRon, ThresholdBasis = @ThresholdBasis, ValidFrom = @ValidFrom, ValidTo = @ValidTo,
                IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
            WHERE Id = @Id;
    END
    ELSE
    BEGIN
        IF EXISTS (SELECT 1 FROM sales.ETransportRule WHERE (CompanyId = @CompanyId OR CompanyId IS NULL) AND CodeKey = UPPER(@Code))
            THROW 52021, N'Există deja o regulă e-Transport cu acest cod.', 1;
        INSERT INTO sales.ETransportRule (CompanyId, Code, Name, Scope, CnCodePrefixes, MinGrossWeightKg, MinValueRon, ThresholdBasis, ValidFrom, ValidTo,
            IsActive, CreatedBy)
        VALUES (@CompanyId, @Code, @Name, @Scope, NULLIF(@CnCodePrefixes, N''), @MinGrossWeightKg, @MinValueRon, @ThresholdBasis, @ValidFrom, @ValidTo,
            @IsActive, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END;
    COMMIT;
    SELECT Id, RowVersion FROM sales.ETransportRule WHERE Id = @Id;
END;
