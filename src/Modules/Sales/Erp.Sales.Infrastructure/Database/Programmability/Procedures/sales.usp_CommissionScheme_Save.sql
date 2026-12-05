CREATE OR ALTER PROCEDURE sales.usp_CommissionScheme_Save
    @CompanyId          int,
    @Id                 int = NULL,
    @Code               nvarchar(20),
    @Name               nvarchar(100),
    @Basis              tinyint,
    @RatePct            decimal(9,4) = NULL,
    @TargetBonusPct     decimal(9,4) = NULL,
    @TargetBonusBasis   tinyint = NULL,
    @LateCollectionDays smallint,
    @ValidFrom          date,
    @ValidTo            date = NULL,
    @IsActive           bit,
    @Tiers              nvarchar(max) = NULL,
    @ExcludedGroups     nvarchar(max) = NULL,
    @RowVersion         binary(8) = NULL,
    @UserId             int
AS
BEGIN
    -- Schema de comision (02.03, V7 3.4): procent simplu sau praguri pe realizarea tintei (cel putin unul dintre ele), bonusul la tinta, grupele de articole
    -- fara comision. Codul e unic in firma fara majuscule exacte (52021). O schema folosita intr-un extras aprobat nu se modifica (52821): se inchide
    -- (doar ValidTo si IsActive se pot schimba) si se creeaza alta. Lipsa (52020); versiune diferita (52017); date invalide (52824).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @T TABLE (FromAchievementPct decimal(9,4) NOT NULL PRIMARY KEY, RatePct decimal(9,4) NOT NULL);
    INSERT INTO @T SELECT FromAchievementPct, RatePct FROM OPENJSON(ISNULL(@Tiers, N'[]')) WITH (FromAchievementPct decimal(9,4), RatePct decimal(9,4));
    DECLARE @G TABLE (ItemGroupId int NOT NULL PRIMARY KEY);
    INSERT INTO @G SELECT DISTINCT [value] FROM OPENJSON(ISNULL(@ExcludedGroups, N'[]'));

    IF LEN(LTRIM(ISNULL(@Code, N''))) = 0 OR LEN(LTRIM(ISNULL(@Name, N''))) = 0 OR ISNULL(@Basis, 0) NOT BETWEEN 1 AND 3
       OR (@RatePct IS NULL AND NOT EXISTS (SELECT 1 FROM @T)) OR @RatePct NOT BETWEEN 0 AND 100
       OR EXISTS (SELECT 1 FROM @T WHERE FromAchievementPct < 0 OR RatePct NOT BETWEEN 0 AND 100)
       OR (@TargetBonusPct IS NOT NULL AND (@TargetBonusPct NOT BETWEEN 0 AND 100 OR ISNULL(@TargetBonusBasis, 0) NOT IN (1, 2)))
       OR ISNULL(@LateCollectionDays, -1) < 0 OR @ValidFrom IS NULL OR @ValidTo < @ValidFrom
       OR EXISTS (SELECT 1 FROM @G AS g WHERE NOT EXISTS (SELECT 1 FROM core.ItemGroup AS x WHERE x.Id = g.ItemGroupId))
        THROW 52824, N'Schema de comision are date invalide.', 1;
    IF EXISTS (SELECT 1 FROM sales.CommissionScheme WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
        THROW 52021, N'Există deja o schemă de comision cu acest cod.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO sales.CommissionScheme (CompanyId, Code, Name, Basis, RatePct, TargetBonusPct, TargetBonusBasis, LateCollectionDays, ValidFrom, ValidTo, IsActive, CreatedBy)
        VALUES (@CompanyId, @Code, @Name, @Basis, @RatePct, @TargetBonusPct, CASE WHEN @TargetBonusPct IS NULL THEN NULL ELSE @TargetBonusBasis END, @LateCollectionDays,
                @ValidFrom, @ValidTo, @IsActive, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Current binary(8) = (SELECT RowVersion FROM sales.CommissionScheme WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
        IF @Current IS NULL
            THROW 52020, N'Schema de comision nu există în firmă.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 52017, N'Schema de comision a fost schimbată de alt utilizator; reîncărcați datele.', 1;

        IF EXISTS (SELECT 1 FROM sales.CommissionStatement WHERE SchemeId = @Id AND [Status] IN (2, 3))
        BEGIN
            IF EXISTS (SELECT 1 FROM sales.CommissionScheme WHERE Id = @Id AND (Code <> @Code OR Name <> @Name OR Basis <> @Basis OR ISNULL(RatePct, -1) <> ISNULL(@RatePct, -1)
                           OR ISNULL(TargetBonusPct, -1) <> ISNULL(@TargetBonusPct, -1) OR ISNULL(TargetBonusBasis, 0) <> ISNULL(CASE WHEN @TargetBonusPct IS NULL THEN NULL ELSE @TargetBonusBasis END, 0)
                           OR LateCollectionDays <> @LateCollectionDays OR ValidFrom <> @ValidFrom))
               OR EXISTS (SELECT FromAchievementPct, RatePct FROM @T EXCEPT SELECT FromAchievementPct, RatePct FROM sales.CommissionTier WHERE SchemeId = @Id)
               OR EXISTS (SELECT FromAchievementPct, RatePct FROM sales.CommissionTier WHERE SchemeId = @Id EXCEPT SELECT FromAchievementPct, RatePct FROM @T)
               OR EXISTS (SELECT ItemGroupId FROM @G EXCEPT SELECT ItemGroupId FROM sales.CommissionSchemeExcludedGroup WHERE SchemeId = @Id)
               OR EXISTS (SELECT ItemGroupId FROM sales.CommissionSchemeExcludedGroup WHERE SchemeId = @Id EXCEPT SELECT ItemGroupId FROM @G)
                THROW 52821, N'Schema e folosită într-un extras aprobat; închideți-o și creați alta.', 1;
        END;

        UPDATE sales.CommissionScheme
        SET Code = @Code, Name = @Name, Basis = @Basis, RatePct = @RatePct, TargetBonusPct = @TargetBonusPct,
            TargetBonusBasis = CASE WHEN @TargetBonusPct IS NULL THEN NULL ELSE @TargetBonusBasis END, LateCollectionDays = @LateCollectionDays, ValidFrom = @ValidFrom,
            ValidTo = @ValidTo, IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
        DELETE FROM sales.CommissionTier WHERE SchemeId = @Id;
        DELETE FROM sales.CommissionSchemeExcludedGroup WHERE SchemeId = @Id;
    END;

    INSERT INTO sales.CommissionTier (SchemeId, FromAchievementPct, RatePct) SELECT @Id, FromAchievementPct, RatePct FROM @T;
    INSERT INTO sales.CommissionSchemeExcludedGroup (SchemeId, ItemGroupId) SELECT @Id, ItemGroupId FROM @G;

    COMMIT;
    SELECT Id, RowVersion FROM sales.CommissionScheme WHERE Id = @Id;
END;
GO
