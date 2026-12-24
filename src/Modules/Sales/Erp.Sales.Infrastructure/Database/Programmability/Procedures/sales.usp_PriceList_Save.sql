CREATE OR ALTER PROCEDURE sales.usp_PriceList_Save
    @CompanyId         int,
    @Id                int = NULL,
    @Code              nvarchar(20),
    @Name              nvarchar(100),
    @Kind              tinyint,
    @CurrencyCode      char(3),
    @PricesIncludeVat  bit,
    @ParentPriceListId int = NULL,
    @ParentAdjustPct   decimal(9,4),
    @RoundingRuleId    int = NULL,
    @PrecisionPolicyId int = NULL,
    @RequiresApproval  bit,
    @ValidFrom         date,
    @ValidTo           date = NULL,
    @PartnerId         int = NULL,
    @IsDefault         bit,
    @IsActive          bit,
    @Notes             nvarchar(500) = NULL,
    @RowVersion        binary(8) = NULL,
    @UserId            int
AS
BEGIN
    -- O lista de preturi (02.03, V2 3.1 si 3.1.1). Lista cu amanuntul: lei, cu TVA, fara partener, neimplicita, fara praguri (52107). Lista proprie: partenerul
    -- e client, una activa pe moneda, nu e implicita si nu e parinte (52120). Parintele: al firmei, nu e lista proprie, aceeasi moneda, aceeasi baza de TVA si
    -- acelasi fel (52103); lantul fara cicluri, cel mult 3 parinti (52102). Lista folosita nu se dezactiveaza, iar lista implicita nu se dezactiveaza
    -- (52118). Codul unei liste folosite nu se schimba, nici moneda, baza de TVA sau felul (52014). Lista implicita noua o inlocuieste pe cea veche
    -- (aceeasi moneda). Cod duplicat (52021); referinta invalida (52018); date invalide (52019); lipsa (52020); versiune diferita (52017).
    -- Cifrele (SP-29): lista (Kind) 1 de vanzare, 2 cu amanuntul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SET @CurrencyCode = UPPER(@CurrencyCode);
    SET @ParentAdjustPct = ISNULL(@ParentAdjustPct, 0);

    IF ISNULL(@Kind, 0) NOT IN (1, 2) OR @ValidFrom IS NULL OR (@ValidTo IS NOT NULL AND @ValidTo < @ValidFrom)
       OR @ParentAdjustPct NOT BETWEEN -90 AND 500 OR (@ParentPriceListId IS NULL AND @ParentAdjustPct <> 0)
        THROW 52019, N'Lista nu e validă: felul, perioada și ajustarea față de părinte (între −90 și +500 %%, doar cu părinte).', 1;

    IF @Kind = 2 AND (@CurrencyCode <> 'RON' OR @PricesIncludeVat = 0 OR @PartnerId IS NOT NULL OR @IsDefault = 1)
        THROW 52107, N'Lista cu amănuntul e în lei, cu TVA inclus, fără partener și nu e lista implicită.', 1;

    IF NOT EXISTS (SELECT 1 FROM core.Currency WHERE Code = @CurrencyCode)
        THROW 52018, N'Moneda nu există.', 1;
    IF @RoundingRuleId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.PriceRoundingRule WHERE Id = @RoundingRuleId AND IsActive = 1)
        THROW 52018, N'Regula de rotunjire nu există sau este inactivă.', 1;
    IF @PrecisionPolicyId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.PrecisionPolicy WHERE Id = @PrecisionPolicyId AND IsActive = 1)
        THROW 52018, N'Politica de precizie nu există sau este inactivă.', 1;

    IF @PartnerId IS NOT NULL
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM core.Partner WHERE Id = @PartnerId AND IsCustomer = 1)
            THROW 52120, N'Lista proprie se face doar pentru un client.', 1;
        IF @IsDefault = 1
            THROW 52120, N'Lista proprie a unui client nu poate fi lista implicită a firmei.', 1;
    END;

    IF @IsDefault = 1 AND @IsActive = 0
        THROW 52118, N'Lista implicită a firmei nu se dezactivează; alegeți întâi altă listă implicită.', 1;

    BEGIN TRANSACTION;

    IF EXISTS (SELECT 1 FROM sales.PriceList WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
        THROW 52021, N'Există deja o listă de prețuri cu acest cod în firmă.', 1;

    IF @PartnerId IS NOT NULL AND @IsActive = 1
       AND EXISTS (SELECT 1 FROM sales.PriceList WITH (UPDLOCK, HOLDLOCK)
                   WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND CurrencyCode = @CurrencyCode AND IsActive = 1 AND (@Id IS NULL OR Id <> @Id))
        THROW 52120, N'Clientul are deja o listă proprie activă în această monedă.', 1;

    -- Parintele si lantul: nivelul parintelui (cate liste are de la el in sus) + inaltimea listei (cate liste are de la ea in jos) <= 4 (lista si 3 parinti).
    IF @ParentPriceListId IS NOT NULL
    BEGIN
        DECLARE @ParentCompany int, @ParentCurrency char(3), @ParentVat bit, @ParentKind tinyint, @ParentPartner int;
        SELECT @ParentCompany = CompanyId, @ParentCurrency = CurrencyCode, @ParentVat = PricesIncludeVat, @ParentKind = Kind, @ParentPartner = PartnerId
        FROM sales.PriceList WHERE Id = @ParentPriceListId;
        IF @ParentCompany IS NULL OR @ParentCompany <> @CompanyId
            THROW 52018, N'Lista părinte nu există în firmă.', 1;
        IF @ParentPriceListId = @Id
            THROW 52102, N'Lista nu poate fi propriul părinte.', 1;
        IF @ParentPartner IS NOT NULL
            THROW 52120, N'Lista proprie a unui client nu poate fi părinte pentru altă listă.', 1;
        IF @ParentCurrency <> @CurrencyCode OR @ParentVat <> @PricesIncludeVat OR @ParentKind <> @Kind
            THROW 52103, N'Lista părinte trebuie să aibă aceeași monedă, aceeași bază de TVA și același fel ca lista.', 1;

        DECLARE @ParentLevel int = 0, @Height int = 1, @Cycle bit = 0;
        WITH Up AS (
            SELECT Id, ParentPriceListId, 1 AS Level FROM sales.PriceList WHERE Id = @ParentPriceListId
            UNION ALL
            SELECT l.Id, l.ParentPriceListId, u.Level + 1 FROM sales.PriceList AS l JOIN Up AS u ON l.Id = u.ParentPriceListId WHERE u.Level < 10
        )
        SELECT @ParentLevel = MAX(Level), @Cycle = MAX(CASE WHEN Id = @Id THEN 1 ELSE 0 END) FROM Up;

        IF @Cycle = 1
            THROW 52102, N'Lanțul listelor ar avea un ciclu: lista părinte coboară din această listă.', 1;

        IF @Id IS NOT NULL
            WITH Down AS (
                SELECT Id, 1 AS Level FROM sales.PriceList WHERE Id = @Id
                UNION ALL
                SELECT l.Id, d.Level + 1 FROM sales.PriceList AS l JOIN Down AS d ON l.ParentPriceListId = d.Id WHERE d.Level < 10
            )
            SELECT @Height = MAX(Level) FROM Down;

        IF @ParentLevel + @Height > 4
            THROW 52102, N'Lanțul listelor are cel mult 3 niveluri de părinți.', 1;
    END;

    DECLARE @IsUsed bit = 0;
    IF @Id IS NOT NULL
    BEGIN
        DECLARE @Old TABLE (Code nvarchar(20), Kind tinyint, CurrencyCode char(3), PricesIncludeVat bit, PartnerId int NULL, IsDefault bit);
        INSERT INTO @Old SELECT Code, Kind, CurrencyCode, PricesIncludeVat, PartnerId, IsDefault FROM sales.PriceList WITH (UPDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF NOT EXISTS (SELECT 1 FROM @Old)
            THROW 52020, N'Lista de prețuri nu există în firmă.', 1;

        DECLARE @UsedByCustomers bit = CASE WHEN EXISTS (SELECT 1 FROM sales.CustomerTerms WHERE PriceListId = @Id)
                                              OR EXISTS (SELECT 1 FROM sales.CustomerGroup WHERE PriceListId = @Id) THEN 1 ELSE 0 END;
        DECLARE @HasChildren bit = CASE WHEN EXISTS (SELECT 1 FROM sales.PriceList WHERE ParentPriceListId = @Id) THEN 1 ELSE 0 END;
        SET @IsUsed = CASE WHEN @UsedByCustomers = 1 OR @HasChildren = 1 OR EXISTS (SELECT 1 FROM sales.PriceListLine WHERE PriceListId = @Id)
                                OR EXISTS (SELECT 1 FROM sales.PriceChange WHERE PriceListId = @Id OR SourcePriceListId = @Id) THEN 1 ELSE 0 END;

        IF @IsUsed = 1 AND EXISTS (SELECT 1 FROM @Old WHERE UPPER(Code) <> UPPER(@Code) OR Kind <> @Kind OR CurrencyCode <> @CurrencyCode
                                                       OR PricesIncludeVat <> @PricesIncludeVat OR ISNULL(PartnerId, 0) <> ISNULL(@PartnerId, 0))
            THROW 52014, N'Lista este folosită; codul, felul, moneda, baza de TVA și partenerul ei nu se mai schimbă.', 1;

        IF @IsActive = 0 AND (@UsedByCustomers = 1 OR EXISTS (SELECT 1 FROM sales.PriceList WHERE ParentPriceListId = @Id AND IsActive = 1))
            THROW 52118, N'Lista este folosită de clienți, de grupe sau ca părinte; nu se dezactivează.', 1;

        IF @PartnerId IS NOT NULL AND (@HasChildren = 1 OR EXISTS (SELECT 1 FROM sales.CustomerGroup WHERE PriceListId = @Id)
                                       OR EXISTS (SELECT 1 FROM sales.CustomerTerms WHERE PriceListId = @Id AND PartnerId <> @PartnerId))
            THROW 52120, N'Lista proprie a unui client nu se atribuie altor clienți, grupelor și nu e părinte.', 1;

        IF @Kind = 2 AND EXISTS (SELECT 1 FROM sales.PriceListLine WHERE PriceListId = @Id AND MinQty > 0)
            THROW 52107, N'Lista cu amănuntul nu are praguri de cantitate.', 1;
    END;

    -- O singura lista implicita activa pe firma si moneda: cea noua o inlocuieste pe cea veche.
    IF @IsDefault = 1
        UPDATE sales.PriceList SET IsDefault = 0, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE CompanyId = @CompanyId AND CurrencyCode = @CurrencyCode AND IsDefault = 1 AND (@Id IS NULL OR Id <> @Id);

    IF @Id IS NULL
    BEGIN
        INSERT INTO sales.PriceList (CompanyId, Code, Name, Kind, CurrencyCode, PricesIncludeVat, ParentPriceListId, ParentAdjustPct, RoundingRuleId,
            PrecisionPolicyId, RequiresApproval, ValidFrom, ValidTo, PartnerId, IsDefault, IsActive, Notes, CreatedBy)
        VALUES (@CompanyId, @Code, @Name, @Kind, @CurrencyCode, @PricesIncludeVat, @ParentPriceListId, @ParentAdjustPct, @RoundingRuleId,
            @PrecisionPolicyId, @RequiresApproval, @ValidFrom, @ValidTo, @PartnerId, @IsDefault, @IsActive, @Notes, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        UPDATE sales.PriceList
        SET Code = @Code, Name = @Name, Kind = @Kind, CurrencyCode = @CurrencyCode, PricesIncludeVat = @PricesIncludeVat, ParentPriceListId = @ParentPriceListId,
            ParentAdjustPct = @ParentAdjustPct, RoundingRuleId = @RoundingRuleId, PrecisionPolicyId = @PrecisionPolicyId, RequiresApproval = @RequiresApproval,
            ValidFrom = @ValidFrom, ValidTo = @ValidTo, PartnerId = @PartnerId, IsDefault = @IsDefault, IsActive = @IsActive, Notes = @Notes,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id AND RowVersion = @RowVersion;

        IF @@ROWCOUNT = 0
            THROW 52017, N'Lista de prețuri a fost modificată de alt utilizator; reîncărcați datele.', 1;
    END;

    COMMIT TRANSACTION;

    SELECT Id, RowVersion FROM sales.PriceList WHERE Id = @Id;
END;
