CREATE OR ALTER PROCEDURE purch.usp_SupplierUomMap_Save
    @Id              int = NULL,
    @PartnerId       int,
    @SupplierUomCode nvarchar(20),
    @ItemVariantId   int = NULL,
    @UomId           int,
    @RowVersion      binary(8) = NULL,
    @ActorId         int
AS
BEGIN
    -- Maparea UM-ului furnizorului (02.04, A1 3.5): un cod al furnizorului are o singura mapare generala si cel mult una pe varianta (53016).
    -- Furnizor, varianta sau UM inexistente: 53015; partener fara rol de furnizor: 53002; UM in afara setului variantei: 53005;
    -- randul lipseste: 53017; versiune diferita: 53014.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SET @SupplierUomCode = LTRIM(RTRIM(@SupplierUomCode));
    IF @SupplierUomCode = N''
        THROW 53016, N'Codul UM de la furnizor este obligatoriu.', 1;

    DECLARE @IsSupplier bit = (SELECT IsSupplier FROM core.Partner WHERE Id = @PartnerId AND IsActive = 1);
    IF @IsSupplier IS NULL
        THROW 53015, N'Furnizorul nu există sau este inactiv.', 1;
    IF @IsSupplier = 0
        THROW 53002, N'Partenerul nu are rolul de furnizor.', 1;

    IF NOT EXISTS (SELECT 1 FROM core.UnitOfMeasure WHERE Id = @UomId AND IsActive = 1)
        THROW 53015, N'Unitatea de măsură nu există sau este inactivă.', 1;

    IF @ItemVariantId IS NOT NULL
    BEGIN
        DECLARE @ItemId int = (SELECT ItemId FROM core.ItemVariant WHERE Id = @ItemVariantId AND IsActive = 1);
        IF @ItemId IS NULL
            THROW 53015, N'Varianta articolului nu există sau este inactivă.', 1;
        IF NOT EXISTS (SELECT 1 FROM core.v_ItemUom WHERE ItemId = @ItemId AND UomId = @UomId)
            THROW 53005, N'Unitatea de măsură nu face parte din setul articolului.', 1;
    END;

    IF EXISTS (SELECT 1 FROM purch.SupplierUomMap WITH (UPDLOCK, HOLDLOCK)
               WHERE PartnerId = @PartnerId AND SupplierUomKey = UPPER(@SupplierUomCode) AND VariantKey = ISNULL(@ItemVariantId, 0) AND (@Id IS NULL OR Id <> @Id))
        THROW 53016, N'Există deja o mapare pentru acest cod UM al furnizorului.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO purch.SupplierUomMap (PartnerId, SupplierUomCode, ItemVariantId, UomId, CreatedBy)
        VALUES (@PartnerId, @SupplierUomCode, @ItemVariantId, @UomId, @ActorId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM purch.SupplierUomMap WHERE Id = @Id)
            THROW 53017, N'Maparea nu există.', 1;

        UPDATE purch.SupplierUomMap
        SET PartnerId = @PartnerId, SupplierUomCode = @SupplierUomCode, ItemVariantId = @ItemVariantId, UomId = @UomId,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        WHERE Id = @Id AND RowVersion = @RowVersion;

        IF @@ROWCOUNT = 0
            THROW 53014, N'Maparea a fost modificată de alt utilizator; reîncărcați datele.', 1;
    END;

    SELECT Id, RowVersion FROM purch.SupplierUomMap WHERE Id = @Id;
END;
