CREATE OR ALTER PROCEDURE purch.usp_SupplierPriceList_Save
    @Id                int = NULL,
    @CompanyId         int,
    @PartnerId         int,
    @Code              nvarchar(30),
    @Name              nvarchar(200),
    @CurrencyCode      char(3),
    @PricesIncludeVat  bit,
    @ValidFrom         date,
    @ValidTo           date = NULL,
    @SourceQuotationId int = NULL,
    @Notes             nvarchar(1000) = NULL,
    @Lines             nvarchar(max),
    @RowVersion        binary(8) = NULL,
    @ActorId           int
AS
BEGIN
    -- Salveaza o lista de preturi in stare de ciorna, cu toate liniile ei (02.04, A1 3.6). @Lines = tablou JSON de obiecte
    -- {ItemVariantId, UomId, MinQty, UnitPrice, DiscountPct, ValidFrom, ValidTo}; liniile se inlocuiesc integral. Furnizor inexistent, moneda sau
    -- varianta inexistenta: 53015; partener fara rol de furnizor: 53002; UM in afara setului articolului: 53005; acelasi prag dublat pe varianta si UM
    -- (cu aceeasi perioada de linie): 53006; lista nu e ciorna, cod existent, valori negative sau lista fara linii: 53016; lista lipseste: 53017;
    -- versiune diferita: 53014. @SourceQuotationId conteaza numai la lista noua, cu o oferta a aceluiasi furnizor, in firma (altfel 53015): legatura cu
    -- oferta din care a fost facuta ramane la salvarea ciornei si se pierde numai daca se schimba furnizorul (R243). Status: 1 ciorna.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SET @Code = LTRIM(RTRIM(@Code));
    SET @Name = LTRIM(RTRIM(@Name));
    SET @Notes = NULLIF(LTRIM(RTRIM(@Notes)), N'');

    IF NULLIF(@Code, N'') IS NULL OR NULLIF(@Name, N'') IS NULL
        THROW 53016, N'Codul și denumirea listei sunt obligatorii.', 1;
    IF @ValidTo IS NOT NULL AND @ValidTo < @ValidFrom
        THROW 53016, N'Sfârșitul valabilității nu poate fi înaintea începutului.', 1;

    DECLARE @IsSupplier bit = (SELECT IsSupplier FROM core.Partner WHERE Id = @PartnerId AND IsActive = 1);
    IF @IsSupplier IS NULL
        THROW 53015, N'Furnizorul nu există sau este inactiv.', 1;
    IF @IsSupplier = 0
        THROW 53002, N'Partenerul nu are rolul de furnizor.', 1;
    IF NOT EXISTS (SELECT 1 FROM core.Currency WHERE Code = @CurrencyCode AND IsActive = 1)
        THROW 53015, N'Moneda nu există sau este inactivă.', 1;

    CREATE TABLE #Lines (
        ItemVariantId int NULL, UomId int NULL, MinQty decimal(19,6) NOT NULL, UnitPrice decimal(19,6) NULL,
        DiscountPct decimal(9,4) NOT NULL, ValidFrom date NULL, ValidTo date NULL);
    INSERT INTO #Lines (ItemVariantId, UomId, MinQty, UnitPrice, DiscountPct, ValidFrom, ValidTo)
    SELECT ItemVariantId, UomId, ISNULL(MinQty, 0), UnitPrice, ISNULL(DiscountPct, 0), ValidFrom, ValidTo
    FROM OPENJSON(ISNULL(@Lines, N'[]')) WITH (
        ItemVariantId int '$.ItemVariantId', UomId int '$.UomId', MinQty decimal(19,6) '$.MinQty', UnitPrice decimal(19,6) '$.UnitPrice',
        DiscountPct decimal(9,4) '$.DiscountPct', ValidFrom date '$.ValidFrom', ValidTo date '$.ValidTo');

    IF NOT EXISTS (SELECT 1 FROM #Lines)
        THROW 53016, N'Lista trebuie să aibă cel puțin o linie.', 1;
    IF EXISTS (SELECT 1 FROM #Lines WHERE ItemVariantId IS NULL OR UomId IS NULL OR UnitPrice IS NULL OR UnitPrice < 0 OR MinQty < 0
                                       OR DiscountPct < 0 OR DiscountPct > 100 OR (ValidFrom IS NOT NULL AND ValidTo IS NOT NULL AND ValidTo < ValidFrom))
        THROW 53016, N'O linie are prag, preț, reducere sau perioadă nevalide.', 1;
    IF EXISTS (SELECT 1 FROM #Lines AS l WHERE NOT EXISTS (SELECT 1 FROM core.ItemVariant AS v WHERE v.Id = l.ItemVariantId AND v.IsActive = 1))
        THROW 53015, N'O linie are o variantă de articol inexistentă sau inactivă.', 1;
    IF EXISTS (SELECT 1 FROM #Lines AS l
               WHERE NOT EXISTS (SELECT 1 FROM core.ItemVariant AS v JOIN core.v_ItemUom AS iu ON iu.ItemId = v.ItemId
                                 WHERE v.Id = l.ItemVariantId AND iu.UomId = l.UomId))
        THROW 53005, N'O linie are o unitate de măsură care nu face parte din setul articolului.', 1;
    IF EXISTS (SELECT 1 FROM #Lines GROUP BY ItemVariantId, UomId, MinQty, ValidFrom HAVING COUNT(*) > 1)
        THROW 53006, N'Pragurile unei variante, în aceeași unitate de măsură, trebuie să fie unice.', 1;

    IF EXISTS (SELECT 1 FROM purch.SupplierPriceList WITH (UPDLOCK, HOLDLOCK)   -- sub RCSI, fara blocare doua salvari simultane trec de verificare
               WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
        THROW 53016, N'Furnizorul are deja o listă cu acest cod.', 1;

    IF @Id IS NULL
    BEGIN
        IF @SourceQuotationId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM purch.SupplierQuotation
                                                          WHERE Id = @SourceQuotationId AND CompanyId = @CompanyId AND PartnerId = @PartnerId)
            THROW 53015, N'Oferta din care se face lista nu este a acestui furnizor.', 1;

        INSERT INTO purch.SupplierPriceList (CompanyId, PartnerId, Code, Name, CurrencyCode, PricesIncludeVat, ValidFrom, ValidTo, SourceQuotationId, Status, Notes, CreatedBy)
        VALUES (@CompanyId, @PartnerId, @Code, @Name, @CurrencyCode, @PricesIncludeVat, @ValidFrom, @ValidTo, @SourceQuotationId, 1, @Notes, @ActorId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Status tinyint = (SELECT Status FROM purch.SupplierPriceList WITH (UPDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
        IF @Status IS NULL
            THROW 53017, N'Lista de prețuri nu există.', 1;
        IF @Status <> 1
            THROW 53016, N'Doar o listă în stare de ciornă se poate modifica; creați o listă nouă care o înlocuiește.', 1;

        UPDATE purch.SupplierPriceList
        SET PartnerId = @PartnerId, Code = @Code, Name = @Name, CurrencyCode = @CurrencyCode, PricesIncludeVat = @PricesIncludeVat, ValidFrom = @ValidFrom,
            ValidTo = @ValidTo, SourceQuotationId = CASE WHEN PartnerId = @PartnerId THEN SourceQuotationId END,
            Notes = @Notes, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        WHERE Id = @Id AND RowVersion = @RowVersion;
        IF @@ROWCOUNT = 0
            THROW 53014, N'Lista a fost modificată de alt utilizator; reîncărcați datele.', 1;

        DELETE FROM purch.SupplierPriceListLine WHERE PriceListId = @Id;
    END;

    INSERT INTO purch.SupplierPriceListLine (PriceListId, ItemVariantId, UomId, MinQty, UnitPrice, DiscountPct, LineValidFrom, LineValidTo)
    SELECT @Id, ItemVariantId, UomId, MinQty, UnitPrice, DiscountPct, ValidFrom, ValidTo FROM #Lines;

    SELECT Id, RowVersion FROM purch.SupplierPriceList WHERE Id = @Id;
END;
