CREATE OR ALTER PROCEDURE purch.usp_SupplierItem_Learn
    @CompanyId          int,
    @PartnerId          int,
    @SellerCode         nvarchar(60) = NULL,
    @SupplierName       nvarchar(300) = NULL,
    @SupplierNameSearch nvarchar(300) = NULL,
    @Gtin               varchar(14) = NULL,
    @ItemVariantId      int,
    @UomId              int,
    @ActorId            int
AS
BEGIN
    -- Invatarea din potrivirea confirmata de om (02.04, A1 4.3): creeaza sau completeaza randul de catalog cu Source = 3, valabil in toate firmele,
    -- ca data viitoare linia sa fie potrivita „sigur” (pasul 3 cu cod, pasul 6 doar cu denumire). Idempotenta: ce exista nu se dubleaza.
    -- Acelasi cod activ in acelasi UM la alta varianta: 53001. Fara cod si fara denumire: 53016.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    -- Randul de catalog si evenimentul CatalogFurnizorModificat (scris de ISupplierCatalog in outbox) trebuie sa fie in aceeasi tranzactie (SP-03):
    -- apelantul (comanda din A5) o deschide; fara ea, randul s-ar salva fara eveniment.
    IF @@TRANCOUNT = 0
        THROW 53016, N'purch.usp_SupplierItem_Learn se apelează doar în tranzacție.', 1;

    SET @SellerCode = NULLIF(LTRIM(RTRIM(@SellerCode)), N'');
    SET @SupplierName = NULLIF(LTRIM(RTRIM(@SupplierName)), N'');
    SET @Gtin = NULLIF(LTRIM(RTRIM(@Gtin)), '');

    IF @SellerCode IS NULL AND @SupplierNameSearch IS NULL
        THROW 53016, N'Linia nu are nici cod, nici denumire de la furnizor; nu se poate învăța.', 1;

    DECLARE @IsSupplier bit = (SELECT IsSupplier FROM core.Partner WHERE Id = @PartnerId AND IsActive = 1);
    IF @IsSupplier IS NULL
        THROW 53015, N'Furnizorul nu există sau este inactiv.', 1;
    IF @IsSupplier = 0
        THROW 53002, N'Partenerul nu are rolul de furnizor.', 1;

    DECLARE @ItemId int = (SELECT ItemId FROM core.ItemVariant WHERE Id = @ItemVariantId AND IsActive = 1);
    IF @ItemId IS NULL
        THROW 53015, N'Varianta articolului nu există sau este inactivă.', 1;
    IF NOT EXISTS (SELECT 1 FROM core.v_ItemUom WHERE ItemId = @ItemId AND UomId = @UomId)
        THROW 53005, N'Unitatea de măsură nu face parte din setul articolului.', 1;

    DECLARE @Key nvarchar(60) = UPPER(REPLACE(@SellerCode, N' ', N''));
    DECLARE @ExistingId int, @ExistingVariantId int;

    IF @SellerCode IS NOT NULL
        SELECT TOP (1) @ExistingId = Id, @ExistingVariantId = ItemVariantId
        FROM purch.SupplierItem WITH (UPDLOCK, HOLDLOCK)
        WHERE PartnerId = @PartnerId AND IsActive = 1 AND SupplierCodeKey = @Key AND PurchaseUomId = @UomId AND (CompanyId IS NULL OR CompanyId = @CompanyId)
        ORDER BY CASE WHEN ItemVariantId = @ItemVariantId THEN 0 ELSE 1 END, Id;
    ELSE
        SELECT TOP (1) @ExistingId = Id, @ExistingVariantId = ItemVariantId
        FROM purch.SupplierItem WITH (UPDLOCK, HOLDLOCK)
        WHERE PartnerId = @PartnerId AND IsActive = 1 AND SupplierCode IS NULL AND SupplierNameSearch = @SupplierNameSearch AND ItemVariantId = @ItemVariantId
          AND PurchaseUomId = @UomId AND (CompanyId IS NULL OR CompanyId = @CompanyId)
        ORDER BY Id;

    IF @ExistingId IS NULL
    BEGIN
        INSERT INTO purch.SupplierItem (CompanyId, PartnerId, ItemVariantId, SupplierCode, SupplierName, SupplierNameSearch, Gtin, PurchaseUomId, Source,
            IsActive, CreatedBy)
        VALUES (NULL, @PartnerId, @ItemVariantId, @SellerCode, @SupplierName, @SupplierNameSearch, @Gtin, @UomId, 3, 1, @ActorId);
    END
    ELSE IF @ExistingVariantId <> @ItemVariantId
        THROW 53001, N'Codul furnizorului este deja legat de altă variantă în acest UM; dezactivați întâi rândul vechi.', 1;
    ELSE
        UPDATE purch.SupplierItem
        SET SupplierName = COALESCE(SupplierName, @SupplierName), SupplierNameSearch = COALESCE(SupplierNameSearch, @SupplierNameSearch),
            Gtin = COALESCE(Gtin, @Gtin), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        WHERE Id = @ExistingId
          AND ((SupplierName IS NULL AND @SupplierName IS NOT NULL) OR (SupplierNameSearch IS NULL AND @SupplierNameSearch IS NOT NULL)
               OR (Gtin IS NULL AND @Gtin IS NOT NULL));
END;
