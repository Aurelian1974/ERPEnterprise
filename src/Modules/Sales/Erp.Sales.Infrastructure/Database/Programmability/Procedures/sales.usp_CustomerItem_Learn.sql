CREATE OR ALTER PROCEDURE sales.usp_CustomerItem_Learn
    @CompanyId          int,
    @PartnerId          int,
    @CustomerCode       nvarchar(60) = NULL,
    @CustomerName       nvarchar(300) = NULL,
    @CustomerNameSearch nvarchar(300) = NULL,
    @ItemVariantId      int,
    @UomId              int,
    @ActorId            int
AS
BEGIN
    -- Invatarea din potrivirea confirmata de om (02.03, V1 4.4): creeaza sau completeaza randul de catalog (Source = 3, valabil in toate firmele),
    -- ca data viitoare linia sa fie potrivita sigur (pasul 3 cu cod, pasul 5 doar cu denumire). Idempotenta. Acelasi cod activ in acelasi UM la alta
    -- varianta: 52002. Fara cod si fara denumire: 52019. Intoarce randul (Id, Created), ca aplicatia sa scrie evenimentul doar cand s-a schimbat ceva.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SET @CustomerCode = NULLIF(LTRIM(RTRIM(@CustomerCode)), N'');
    SET @CustomerName = NULLIF(LTRIM(RTRIM(@CustomerName)), N'');
    SET @CustomerNameSearch = NULLIF(@CustomerNameSearch, N'');

    IF @CustomerCode IS NULL AND @CustomerNameSearch IS NULL
        THROW 52019, N'Linia nu are nici cod, nici denumire de la client; nu se poate învăța.', 1;

    DECLARE @IsCustomer bit = (SELECT IsCustomer FROM core.Partner WHERE Id = @PartnerId AND IsActive = 1);
    IF @IsCustomer IS NULL
        THROW 52018, N'Clientul nu există sau este inactiv.', 1;
    IF @IsCustomer = 0
        THROW 52001, N'Partenerul nu are rolul de client.', 1;

    DECLARE @ItemId int = (SELECT ItemId FROM core.ItemVariant WHERE Id = @ItemVariantId AND IsActive = 1);
    IF @ItemId IS NULL
        THROW 52018, N'Varianta articolului nu există sau este inactivă.', 1;
    IF NOT EXISTS (SELECT 1 FROM core.v_ItemUom WHERE ItemId = @ItemId AND UomId = @UomId)
        THROW 52003, N'Unitatea de măsură nu face parte din setul articolului.', 1;

    DECLARE @Key nvarchar(60) = UPPER(REPLACE(@CustomerCode, N' ', N''));
    DECLARE @ExistingId int, @ExistingVariantId int, @Changed bit = 0;

    BEGIN TRANSACTION;

    IF @CustomerCode IS NOT NULL
        SELECT TOP (1) @ExistingId = Id, @ExistingVariantId = ItemVariantId
        FROM sales.CustomerItem WITH (UPDLOCK, HOLDLOCK)
        WHERE PartnerId = @PartnerId AND IsActive = 1 AND CustomerCodeKey = @Key AND OrderUomId = @UomId AND (CompanyId IS NULL OR CompanyId = @CompanyId)
        ORDER BY CASE WHEN ItemVariantId = @ItemVariantId THEN 0 ELSE 1 END, Id;
    ELSE
        SELECT TOP (1) @ExistingId = Id, @ExistingVariantId = ItemVariantId
        FROM sales.CustomerItem WITH (UPDLOCK, HOLDLOCK)
        WHERE PartnerId = @PartnerId AND IsActive = 1 AND CustomerCode IS NULL AND CustomerNameSearch = @CustomerNameSearch AND ItemVariantId = @ItemVariantId
          AND OrderUomId = @UomId AND (CompanyId IS NULL OR CompanyId = @CompanyId)
        ORDER BY Id;

    IF @ExistingId IS NULL
    BEGIN
        INSERT INTO sales.CustomerItem (CompanyId, PartnerId, ItemVariantId, CustomerCode, CustomerName, CustomerNameSearch, OrderUomId, Source, IsActive, CreatedBy)
        VALUES (NULL, @PartnerId, @ItemVariantId, @CustomerCode, @CustomerName, @CustomerNameSearch, @UomId, 3, 1, @ActorId);
        SELECT @ExistingId = SCOPE_IDENTITY(), @Changed = 1;
    END
    ELSE IF @ExistingVariantId <> @ItemVariantId
        THROW 52002, N'Codul clientului este deja legat de altă variantă în acest UM; dezactivați întâi rândul vechi.', 1;
    ELSE
    BEGIN
        UPDATE sales.CustomerItem
        SET CustomerName = COALESCE(CustomerName, @CustomerName), CustomerNameSearch = COALESCE(CustomerNameSearch, @CustomerNameSearch),
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        WHERE Id = @ExistingId
          AND ((CustomerName IS NULL AND @CustomerName IS NOT NULL) OR (CustomerNameSearch IS NULL AND @CustomerNameSearch IS NOT NULL));
        SET @Changed = CASE WHEN @@ROWCOUNT > 0 THEN 1 ELSE 0 END;
    END;

    COMMIT TRANSACTION;

    SELECT @ExistingId AS Id, @Changed AS Changed;
END;
