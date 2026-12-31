CREATE OR ALTER PROCEDURE purch.usp_SupplierItem_Save
    @Id                  int = NULL,
    @CompanyId           int,
    @AllCompanies        bit,
    @PartnerId           int,
    @ItemVariantId       int,
    @SupplierCode        nvarchar(60) = NULL,
    @SupplierName        nvarchar(300) = NULL,
    @SupplierNameSearch  nvarchar(300) = NULL,
    @Gtin                varchar(14) = NULL,
    @PurchaseUomId       int,
    @MinOrderQty         decimal(19,6) = NULL,
    @OrderMultiple       decimal(19,6) = NULL,
    @LeadTimeDays        smallint = NULL,
    @IsPreferred         bit,
    @CountryOfOriginCode char(2) = NULL,
    @Source              tinyint,
    @IsActive            bit,
    @RowVersion          binary(8) = NULL,
    @ActorId             int
AS
BEGIN
    -- Un rand din catalogul furnizorului (02.04, A1 3.5). Furnizor inexistent sau varianta inexistenta: 53015; partener fara rol de furnizor: 53002;
    -- UM in afara setului articolului: 53005; acelasi cod activ in acelasi UM la alt rand: 53001; al doilea preferat pe varianta: 53003;
    -- randul lipseste: 53017; versiune diferita: 53014; nimic de identificat (fara cod, denumire si GTIN): 53016.
    -- Codul se compara cu randurile cu aceeasi valabilitate (toate firmele sau firma), iar randul general si cu cele ale firmelor. Exceptie: randul invatat (Source = 3) numai pentru
    -- o firma sta langa cel general, fiindca invatarea nu il schimba pe acesta pentru celelalte firme (usp_SupplierItem_Learn). Source 1 = scris de om, 2 = importat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SET @SupplierCode = NULLIF(LTRIM(RTRIM(@SupplierCode)), N'');
    SET @SupplierName = NULLIF(LTRIM(RTRIM(@SupplierName)), N'');
    SET @Gtin = NULLIF(LTRIM(RTRIM(@Gtin)), '');

    IF @SupplierCode IS NULL AND @SupplierName IS NULL AND @Gtin IS NULL
        THROW 53016, N'Completați codul, denumirea sau GTIN-ul de la furnizor.', 1;

    DECLARE @IsSupplier bit = (SELECT IsSupplier FROM core.Partner WHERE Id = @PartnerId AND IsActive = 1);
    IF @IsSupplier IS NULL
        THROW 53015, N'Furnizorul nu există sau este inactiv.', 1;
    IF @IsSupplier = 0
        THROW 53002, N'Partenerul nu are rolul de furnizor.', 1;

    DECLARE @ItemId int = (SELECT ItemId FROM core.ItemVariant WHERE Id = @ItemVariantId AND IsActive = 1);
    IF @ItemId IS NULL
        THROW 53015, N'Varianta articolului nu există sau este inactivă.', 1;

    IF NOT EXISTS (SELECT 1 FROM core.v_ItemUom WHERE ItemId = @ItemId AND UomId = @PurchaseUomId)
        THROW 53005, N'Unitatea de măsură nu face parte din setul articolului.', 1;

    DECLARE @RowCompanyId int = CASE WHEN @AllCompanies = 1 THEN NULL ELSE @CompanyId END;
    DECLARE @Key nvarchar(60) = UPPER(REPLACE(@SupplierCode, N' ', N''));

    IF @IsActive = 1
    BEGIN
        IF @SupplierCode IS NOT NULL AND EXISTS (
            SELECT 1 FROM purch.SupplierItem WITH (UPDLOCK, HOLDLOCK)
            WHERE PartnerId = @PartnerId AND IsActive = 1 AND SupplierCodeKey = @Key AND PurchaseUomId = @PurchaseUomId AND (@Id IS NULL OR Id <> @Id)
              AND (CompanyKey = ISNULL(@RowCompanyId, 0) OR (CompanyId IS NULL AND @Source <> 3) OR (@RowCompanyId IS NULL AND Source <> 3)))
            THROW 53001, N'Acest cod al furnizorului este deja activ, în aceeași unitate de măsură; dezactivați întâi rândul vechi.', 1;

        IF @IsPreferred = 1 AND EXISTS (
            SELECT 1 FROM purch.SupplierItem WITH (UPDLOCK, HOLDLOCK)
            WHERE ItemVariantId = @ItemVariantId AND IsActive = 1 AND IsPreferred = 1 AND (@Id IS NULL OR Id <> @Id)
              AND (CompanyId IS NULL OR @RowCompanyId IS NULL OR CompanyId = @RowCompanyId))
            THROW 53003, N'Varianta are deja un furnizor preferat în firmă.', 1;
    END;

    IF @Id IS NULL
    BEGIN
        INSERT INTO purch.SupplierItem (CompanyId, PartnerId, ItemVariantId, SupplierCode, SupplierName, SupplierNameSearch, Gtin, PurchaseUomId, MinOrderQty,
            OrderMultiple, LeadTimeDays, IsPreferred, CountryOfOriginCode, Source, IsActive, CreatedBy)
        VALUES (@RowCompanyId, @PartnerId, @ItemVariantId, @SupplierCode, @SupplierName, @SupplierNameSearch, @Gtin, @PurchaseUomId, @MinOrderQty,
            @OrderMultiple, @LeadTimeDays, @IsPreferred, @CountryOfOriginCode, @Source, @IsActive, @ActorId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM purch.SupplierItem WHERE Id = @Id AND (CompanyId IS NULL OR CompanyId = @CompanyId))
            THROW 53017, N'Rândul din catalog nu există.', 1;

        UPDATE purch.SupplierItem
        SET CompanyId = @RowCompanyId, PartnerId = @PartnerId, ItemVariantId = @ItemVariantId, SupplierCode = @SupplierCode, SupplierName = @SupplierName,
            SupplierNameSearch = @SupplierNameSearch, Gtin = @Gtin, PurchaseUomId = @PurchaseUomId, MinOrderQty = @MinOrderQty,
            OrderMultiple = @OrderMultiple, LeadTimeDays = @LeadTimeDays, IsPreferred = @IsPreferred, CountryOfOriginCode = @CountryOfOriginCode,
            Source = @Source, IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        WHERE Id = @Id AND RowVersion = @RowVersion;

        IF @@ROWCOUNT = 0
            THROW 53014, N'Rândul a fost modificat de alt utilizator; reîncărcați datele.', 1;
    END;

    SELECT Id, RowVersion FROM purch.SupplierItem WHERE Id = @Id;
END;
