CREATE OR ALTER PROCEDURE purch.usp_SupplierItem_SetActive
    @CompanyId int,
    @Id        int,
    @IsActive  bit,
    @ActorId   int
AS
BEGIN
    -- Dezactiveaza sau reactiveaza un rand de catalog (02.04, A1 3.5; un rand folosit nu se sterge). Reactivarea reverifica unicitatea codului (53001)
    -- si pe cea a preferatului (53003). Randul lipseste: 53017. Randul invatat (Source = 3) numai pentru o firma sta langa cel general cu acelasi cod si UM
    -- (usp_SupplierItem_Save).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @PartnerId int, @ItemVariantId int, @RowCompanyId int, @Key nvarchar(60), @UomId int, @IsPreferred bit, @Source tinyint,
            @Found bit = 0;
    SELECT @PartnerId = PartnerId, @ItemVariantId = ItemVariantId, @RowCompanyId = CompanyId, @Key = SupplierCodeKey, @UomId = PurchaseUomId,
           @IsPreferred = IsPreferred, @Source = Source, @Found = 1
    FROM purch.SupplierItem WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND (CompanyId IS NULL OR CompanyId = @CompanyId);

    IF @Found = 0
        THROW 53017, N'Rândul din catalog nu există.', 1;

    IF @IsActive = 1
    BEGIN
        IF @Key IS NOT NULL AND EXISTS (
            SELECT 1 FROM purch.SupplierItem
            WHERE PartnerId = @PartnerId AND IsActive = 1 AND SupplierCodeKey = @Key AND PurchaseUomId = @UomId AND Id <> @Id
              AND (CompanyKey = ISNULL(@RowCompanyId, 0) OR (CompanyId IS NULL AND @Source <> 3) OR (@RowCompanyId IS NULL AND Source <> 3)))
            THROW 53001, N'Acest cod al furnizorului este deja activ, în aceeași unitate de măsură; dezactivați întâi rândul vechi.', 1;

        IF @IsPreferred = 1 AND EXISTS (
            SELECT 1 FROM purch.SupplierItem
            WHERE ItemVariantId = @ItemVariantId AND IsActive = 1 AND IsPreferred = 1 AND Id <> @Id
              AND (CompanyId IS NULL OR @RowCompanyId IS NULL OR CompanyId = @RowCompanyId))
            THROW 53003, N'Varianta are deja un furnizor preferat în firmă.', 1;
    END;

    UPDATE purch.SupplierItem SET IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId WHERE Id = @Id;

    -- Datele randului, pentru evenimentul CatalogFurnizorModificat.
    SELECT PartnerId, ItemVariantId, SupplierCode, PurchaseUomId, IsPreferred, IsActive FROM purch.SupplierItem WHERE Id = @Id;
END;
