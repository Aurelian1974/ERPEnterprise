CREATE OR ALTER PROCEDURE sales.usp_DiscountRule_Save
    @CompanyId             int,
    @Id                    int = NULL,
    @Code                  nvarchar(20),
    @Name                  nvarchar(100),
    @Kind                  tinyint,
    @Level                 tinyint,
    @Calc                  tinyint,
    @Value                 decimal(19,6) = NULL,
    @IsEditable            bit = 0,
    @MaxValue              decimal(19,6) = NULL,
    @TierBasis             tinyint = NULL,
    @CurrencyCode          char(3) = NULL,
    @IsPromotion           bit = 0,
    @ExclusiveGroup        varchar(20) = NULL,
    @Priority              smallint = 100,
    @Presentation          tinyint = NULL,
    @DocumentTypes         tinyint,
    @PaymentMethodId       int = NULL,
    @MinDocumentAmount     decimal(19,4) = NULL,
    @BuyQty                decimal(19,6) = NULL,
    @FreeItemVariantId     int = NULL,
    @FreeQty               decimal(19,6) = NULL,
    @MaxFreeQty            decimal(19,6) = NULL,
    @FreeGoodsVatTreatment tinyint = NULL,
    @ValidFrom             date,
    @ValidTo               date = NULL,
    @Notes                 nvarchar(500) = NULL,
    @Targets               sales.DiscountTargetList READONLY,
    @Tiers                 sales.DiscountTierList READONLY,
    @Roles                 core.IdList READONLY,
    @RowVersion            binary(8) = NULL,
    @UserId                int
AS
BEGIN
    -- Regula de discount (02.03, V2 3.6), in tranzactia apelantului: antetul, conditiile, pragurile si rolurile se rescriu impreuna. Regula noua e ciorna;
    -- starea se schimba cu sales.usp_DiscountRule_SetStatus. Reguli (52109): procent 0–100, suma pe document doar la nivelul document, bonus doar automat,
    -- pe linie, cu cantitati si tratament fiscal, praguri cu baza si fara valoare fixa, regula editabila doar optionala si cu maxim, sumele cu moneda,
    -- valabilitate corecta. Codul e unic pe firma, fara diferenta de majuscule (52021). Referinte inexistente (52018); lipsa (52020); versiune (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SET @Code = LTRIM(RTRIM(@Code));
    SET @Name = LTRIM(RTRIM(@Name));
    SET @ExclusiveGroup = NULLIF(UPPER(LTRIM(RTRIM(@ExclusiveGroup))), '');
    DECLARE @HasTiers bit = CASE WHEN EXISTS (SELECT 1 FROM @Tiers) THEN 1 ELSE 0 END;

    IF ISNULL(@Code, N'') = N'' OR ISNULL(@Name, N'') = N'' OR @Kind NOT IN (1, 2) OR @Level NOT IN (1, 2) OR @Calc NOT BETWEEN 1 AND 4
       OR ISNULL(@DocumentTypes, 0) NOT BETWEEN 1 AND 31 OR @ValidFrom IS NULL OR (@ValidTo IS NOT NULL AND @ValidTo < @ValidFrom)
       OR (@Presentation IS NOT NULL AND @Presentation NOT BETWEEN 1 AND 3)
        THROW 52109, N'Regula de discount nu e validă: felul, nivelul, calculul, documentele sau perioada.', 1;
    IF @Calc = 1 AND (@Value NOT BETWEEN 0 AND 100 OR @MaxValue NOT BETWEEN 0 AND 100 OR EXISTS (SELECT 1 FROM @Tiers WHERE [Value] NOT BETWEEN 0 AND 100))
        THROW 52109, N'Procentul de discount este între 0 și 100.', 1;
    IF @Calc = 3 AND @Level <> 2
        THROW 52109, N'Suma pe document se acordă doar la nivelul documentului.', 1;
    IF @Calc = 4 AND (@Level <> 1 OR @Kind <> 1 OR ISNULL(@BuyQty, 0) <= 0 OR ISNULL(@FreeQty, 0) <= 0 OR ISNULL(@FreeGoodsVatTreatment, 0) NOT IN (1, 2)
                      OR (@MaxFreeQty IS NOT NULL AND @MaxFreeQty <= 0) OR @HasTiers = 1)
        THROW 52109, N'Bonusul în marfă e o regulă automată pe linie, cu cantitatea de cumpărat, cantitatea gratuită și tratamentul fiscal.', 1;
    IF @Calc <> 4 AND @HasTiers = 0 AND @Value IS NULL AND NOT (@IsEditable = 1 AND @MaxValue IS NOT NULL)
        THROW 52109, N'Regula are o valoare sau praguri.', 1;
    IF @HasTiers = 1 AND (@Value IS NOT NULL OR ISNULL(@TierBasis, 0) NOT BETWEEN 1 AND 4 OR EXISTS (SELECT 1 FROM @Tiers WHERE Threshold < 0 OR [Value] < 0)
                          OR (@Level = 2 AND @TierBasis NOT IN (2, 4)))
        THROW 52109, N'Regula cu praguri nu are valoare fixă; pragurile sunt crescătoare, cu baza de calcul aleasă.', 1;
    IF @IsEditable = 1 AND (@Kind <> 2 OR @MaxValue IS NULL)
        THROW 52109, N'Doar o regulă opțională poate fi editabilă, cu valoarea maximă.', 1;
    IF @Calc IN (2, 3) AND @CurrencyCode IS NULL
        THROW 52109, N'Discountul în sumă are moneda.', 1;
    IF @Kind = 1 AND EXISTS (SELECT 1 FROM @Roles)
        THROW 52109, N'Rolurile se aleg doar la regulile opționale.', 1;
    IF EXISTS (SELECT 1 FROM @Targets WHERE TargetKind NOT IN (1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 13))
        THROW 52109, N'Tipul condiției nu e cunoscut.', 1;

    IF @CurrencyCode IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Currency WHERE Code = @CurrencyCode)
        THROW 52018, N'Moneda nu există.', 1;
    IF @PaymentMethodId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.PaymentMethod WHERE Id = @PaymentMethodId)
        THROW 52018, N'Modalitatea de plată nu există.', 1;
    IF @FreeItemVariantId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.ItemVariant WHERE Id = @FreeItemVariantId)
        THROW 52018, N'Articolul gratuit nu există.', 1;
    IF EXISTS (SELECT 1 FROM @Roles AS r WHERE NOT EXISTS (SELECT 1 FROM core.Role AS x WHERE x.Id = r.Id))
        THROW 52018, N'Un rol al regulii nu există.', 1;
    IF EXISTS (SELECT 1 FROM @Targets AS t WHERE
               (t.TargetKind = 1 AND NOT EXISTS (SELECT 1 FROM core.Partner AS x WHERE x.Id = t.TargetId))
            OR (t.TargetKind = 2 AND NOT EXISTS (SELECT 1 FROM sales.CustomerGroup AS x WHERE x.Id = t.TargetId))
            OR (t.TargetKind = 3 AND NOT EXISTS (SELECT 1 FROM sales.SalesChannel AS x WHERE x.Id = t.TargetId))
            OR (t.TargetKind = 4 AND NOT EXISTS (SELECT 1 FROM sales.SalesZone AS x WHERE x.Id = t.TargetId))
            OR (t.TargetKind = 5 AND NOT EXISTS (SELECT 1 FROM sales.SalesAgent AS x WHERE x.Id = t.TargetId AND x.CompanyId = @CompanyId))
            OR (t.TargetKind = 7 AND NOT EXISTS (SELECT 1 FROM sales.PriceList AS x WHERE x.Id = t.TargetId AND x.CompanyId = @CompanyId))
            OR (t.TargetKind = 9 AND NOT EXISTS (SELECT 1 FROM core.ItemVariant AS x WHERE x.Id = t.TargetId))
            OR (t.TargetKind = 10 AND NOT EXISTS (SELECT 1 FROM core.Item AS x WHERE x.Id = t.TargetId))
            OR (t.TargetKind = 13 AND NOT EXISTS (SELECT 1 FROM core.ItemGroup AS x WHERE x.Id = t.TargetId)))
        THROW 52018, N'O condiție a regulii trimite la o înregistrare care nu există.', 1;
    IF EXISTS (SELECT 1 FROM sales.DiscountRule WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
        THROW 52021, N'Există deja o regulă de discount cu acest cod.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO sales.DiscountRule (CompanyId, Code, Name, Kind, [Level], Calc, [Value], IsEditable, MaxValue, TierBasis, CurrencyCode, IsPromotion,
            ExclusiveGroup, Priority, Presentation, DocumentTypes, PaymentMethodId, MinDocumentAmount, BuyQty, FreeItemVariantId, FreeQty, MaxFreeQty,
            FreeGoodsVatTreatment, ValidFrom, ValidTo, Notes, CreatedBy)
        VALUES (@CompanyId, @Code, @Name, @Kind, @Level, @Calc, @Value, @IsEditable, @MaxValue, @TierBasis, @CurrencyCode, @IsPromotion, @ExclusiveGroup,
            @Priority, @Presentation, @DocumentTypes, @PaymentMethodId, @MinDocumentAmount, @BuyQty, @FreeItemVariantId, @FreeQty, @MaxFreeQty,
            @FreeGoodsVatTreatment, @ValidFrom, @ValidTo, NULLIF(LTRIM(RTRIM(@Notes)), N''), @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Current binary(8) = (SELECT RowVersion FROM sales.DiscountRule WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
        IF @Current IS NULL
            THROW 52020, N'Regula de discount nu există în firmă.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 52017, N'Regula a fost schimbată de alt utilizator; reîncărcați datele.', 1;

        UPDATE sales.DiscountRule
        SET Code = @Code, Name = @Name, Kind = @Kind, [Level] = @Level, Calc = @Calc, [Value] = @Value, IsEditable = @IsEditable, MaxValue = @MaxValue,
            TierBasis = @TierBasis, CurrencyCode = @CurrencyCode, IsPromotion = @IsPromotion, ExclusiveGroup = @ExclusiveGroup, Priority = @Priority,
            Presentation = @Presentation, DocumentTypes = @DocumentTypes, PaymentMethodId = @PaymentMethodId, MinDocumentAmount = @MinDocumentAmount,
            BuyQty = @BuyQty, FreeItemVariantId = @FreeItemVariantId, FreeQty = @FreeQty, MaxFreeQty = @MaxFreeQty,
            FreeGoodsVatTreatment = @FreeGoodsVatTreatment, ValidFrom = @ValidFrom, ValidTo = @ValidTo, Notes = NULLIF(LTRIM(RTRIM(@Notes)), N''),
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;

        DELETE FROM sales.DiscountRuleTarget WHERE DiscountRuleId = @Id;
        DELETE FROM sales.DiscountRuleTier WHERE DiscountRuleId = @Id;
        DELETE FROM sales.DiscountRuleRole WHERE DiscountRuleId = @Id;
    END;

    INSERT INTO sales.DiscountRuleTarget (DiscountRuleId, TargetKind, TargetId, IsExcluded) SELECT @Id, TargetKind, TargetId, IsExcluded FROM @Targets;
    INSERT INTO sales.DiscountRuleTier (DiscountRuleId, Threshold, [Value]) SELECT @Id, Threshold, [Value] FROM @Tiers;
    INSERT INTO sales.DiscountRuleRole (DiscountRuleId, RoleId) SELECT @Id, Id FROM @Roles;

    SELECT Id, Code, [Status], ValidFrom, ValidTo, RowVersion FROM sales.DiscountRule WHERE Id = @Id;
END;
