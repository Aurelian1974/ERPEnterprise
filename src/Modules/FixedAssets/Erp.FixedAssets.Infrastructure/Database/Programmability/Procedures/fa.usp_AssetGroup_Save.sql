CREATE OR ALTER PROCEDURE fa.usp_AssetGroup_Save
    @CompanyId                       int,
    @Id                              int = NULL,
    @Code                            varchar(20),
    @Name                            nvarchar(100),
    @Nature                          tinyint,
    @DefaultClassificationId         int,
    @AssetAccountCode                varchar(20),
    @DepreciationAccountCode         varchar(20),
    @DepreciationExpenseAccountCode  varchar(20),
    @ImpairmentAccountCode           varchar(20),
    @RevaluationReserveAccountCode   varchar(20),
    @RevaluationAffectsTax           bit,
    @NonDeductibleShare              decimal(5,2),
    @FiscalDepreciationCap           decimal(19,4),
    @MinCapitalizationAmount         decimal(19,4),
    @AllowBelowThreshold             bit,
    @ComponentPolicy                 tinyint,
    @TrackSerialNumber               bit,
    @RequireResponsible              bit,
    @RequireLocation                 bit,
    @LabelFormatId                   int,
    @InventoryNumberSeriesId         int,
    @IsActive                        bit,
    @Books                           fa.AssetGroupBookList READONLY,
    @AllowedProfiles                 fa.AssetGroupAllowedProfileList READONLY,
    @RowVersion                      binary(8) = NULL,
    @UserId                          int,
    @IntangibleKind                  tinyint = 0
AS
BEGIN
    -- Grupa noua sau modificata, cu regimurile ei (02.15 M1 3.5). Conturile si restrictiile fiscale sunt verificate de aplicatie (Finante C1, 3.6);
    -- aici: codul unic in firma fara majuscule (65017), clasa aleasa cu durata si neabrogata (65002), seria si eticheta proprii (65015).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF EXISTS (SELECT 1 FROM fa.AssetGroup WITH (UPDLOCK, HOLDLOCK)
               WHERE CompanyId = @CompanyId AND CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
        THROW 65017, N'Există deja o grupă cu acest cod în firmă.', 1;

    IF @DefaultClassificationId IS NOT NULL AND NOT EXISTS (
        SELECT 1 FROM fa.AssetClassification
        WHERE Id = @DefaultClassificationId AND IsSelectable = 1 AND (ValidTo IS NULL OR ValidTo >= CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date)))
        THROW 65002, N'Clasa aleasă nu are durată de amortizare sau este abrogată.', 1;

    IF (@InventoryNumberSeriesId IS NOT NULL AND NOT EXISTS (
            SELECT 1 FROM fa.InventoryNumberSeries WHERE Id = @InventoryNumberSeriesId AND CompanyId = @CompanyId AND IsActive = 1))
       OR (@LabelFormatId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM fa.LabelFormat WHERE Id = @LabelFormatId AND IsActive = 1))
       OR EXISTS (SELECT 1 FROM @Books AS b LEFT JOIN fa.DepreciationProfile AS p ON p.Id = b.DepreciationProfileId AND p.IsActive = 1
                  WHERE p.Id IS NULL)
       OR EXISTS (SELECT 1 FROM @AllowedProfiles AS a LEFT JOIN fa.DepreciationProfile AS p ON p.Id = a.DepreciationProfileId AND p.IsActive = 1
                  WHERE p.Id IS NULL)
        THROW 65015, N'Seria, eticheta sau un profil ales nu există sau este inactiv.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO fa.AssetGroup (CompanyId, Code, Name, Nature, DefaultClassificationId, AssetAccountCode, DepreciationAccountCode,
            DepreciationExpenseAccountCode, ImpairmentAccountCode, RevaluationReserveAccountCode, RevaluationAffectsTax, NonDeductibleShare,
            FiscalDepreciationCap, MinCapitalizationAmount, AllowBelowThreshold, ComponentPolicy, TrackSerialNumber, RequireResponsible, RequireLocation,
            LabelFormatId, InventoryNumberSeriesId, IsActive, IntangibleKind, CreatedBy)
        VALUES (@CompanyId, @Code, @Name, @Nature, @DefaultClassificationId, @AssetAccountCode, @DepreciationAccountCode,
            @DepreciationExpenseAccountCode, @ImpairmentAccountCode, @RevaluationReserveAccountCode, @RevaluationAffectsTax, @NonDeductibleShare,
            @FiscalDepreciationCap, @MinCapitalizationAmount, @AllowBelowThreshold, @ComponentPolicy, @TrackSerialNumber, @RequireResponsible,
            @RequireLocation, @LabelFormatId, @InventoryNumberSeriesId, @IsActive, @IntangibleKind, @UserId);
        SET @Id = CAST(SCOPE_IDENTITY() AS int);
    END
    ELSE
    BEGIN
        DECLARE @Current binary(8);
        SELECT @Current = RowVersion FROM fa.AssetGroup WITH (UPDLOCK, ROWLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Current IS NULL
            THROW 65015, N'Grupa nu există.', 1;
        IF @Current <> @RowVersion
            THROW 65016, N'Grupa a fost modificată de alt utilizator.', 1;

        UPDATE fa.AssetGroup
        SET Code = @Code, Name = @Name, Nature = @Nature, DefaultClassificationId = @DefaultClassificationId, AssetAccountCode = @AssetAccountCode,
            DepreciationAccountCode = @DepreciationAccountCode, DepreciationExpenseAccountCode = @DepreciationExpenseAccountCode,
            ImpairmentAccountCode = @ImpairmentAccountCode, RevaluationReserveAccountCode = @RevaluationReserveAccountCode,
            RevaluationAffectsTax = @RevaluationAffectsTax, NonDeductibleShare = @NonDeductibleShare, FiscalDepreciationCap = @FiscalDepreciationCap,
            MinCapitalizationAmount = @MinCapitalizationAmount, AllowBelowThreshold = @AllowBelowThreshold, ComponentPolicy = @ComponentPolicy,
            TrackSerialNumber = @TrackSerialNumber, RequireResponsible = @RequireResponsible, RequireLocation = @RequireLocation,
            LabelFormatId = @LabelFormatId, InventoryNumberSeriesId = @InventoryNumberSeriesId, IsActive = @IsActive, IntangibleKind = @IntangibleKind,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
    END;

    -- Regimurile: lista trimisa e completa; profilurile permise se rescriu pe fiecare regim.
    DELETE a FROM fa.AssetGroupAllowedProfile AS a JOIN fa.AssetGroupBook AS b ON b.Id = a.AssetGroupBookId WHERE b.AssetGroupId = @Id;
    DELETE FROM fa.AssetGroupBook WHERE AssetGroupId = @Id AND BookCode NOT IN (SELECT BookCode FROM @Books);

    UPDATE b
    SET DepreciationProfileId = s.DepreciationProfileId, DefaultLifeMonths = s.DefaultLifeMonths, StartConvention = s.StartConvention
    FROM fa.AssetGroupBook AS b JOIN @Books AS s ON s.BookCode = b.BookCode
    WHERE b.AssetGroupId = @Id;

    INSERT INTO fa.AssetGroupBook (AssetGroupId, BookCode, DepreciationProfileId, DefaultLifeMonths, StartConvention)
    SELECT @Id, s.BookCode, s.DepreciationProfileId, s.DefaultLifeMonths, s.StartConvention
    FROM @Books AS s
    WHERE NOT EXISTS (SELECT 1 FROM fa.AssetGroupBook AS b WHERE b.AssetGroupId = @Id AND b.BookCode = s.BookCode);

    INSERT INTO fa.AssetGroupAllowedProfile (AssetGroupBookId, DepreciationProfileId)
    SELECT b.Id, a.DepreciationProfileId
    FROM @AllowedProfiles AS a JOIN fa.AssetGroupBook AS b ON b.AssetGroupId = @Id AND b.BookCode = a.BookCode;

    SELECT Id, RowVersion FROM fa.AssetGroup WHERE Id = @Id;
END;
