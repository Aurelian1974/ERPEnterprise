CREATE OR ALTER PROCEDURE purch.usp_Rfq_Save
    @Id                  bigint = NULL,
    @CompanyId           int,
    @TransactionTypeId   int,
    @DocDate             date,
    @BuyerUserId         int,
    @ResponseDueAt       date,
    @DeliveryWarehouseId int = NULL,
    @DeliveryDate        date = NULL,
    @CurrencyCode        char(3) = NULL,
    @Incoterm            varchar(3) = NULL,
    @MessageToSuppliers  nvarchar(2000) = NULL,
    @Language            char(2),
    @Lines               nvarchar(max),
    @Suppliers           nvarchar(max),
    @RowVersion          binary(8) = NULL,
    @UserId              int
AS
BEGIN
    -- Ciorna cererii de oferta (02.04 A2 3.4): antetul, liniile (pastrate pe numarul liniei, ca legaturile RFQ din necesar sa ramana valide) si furnizorii invitati.
    -- Doar ciorna se modifica; furnizorul trebuie sa aiba rolul de furnizor si sa nu fie blocat (53002; 53010, cu numele tuturor celor blocati in firma);
    -- versiune diferita: 53014. Rfq.Status: 1 ciorna.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @L TABLE (LineNumber smallint PRIMARY KEY, ItemVariantId int NULL, Description nvarchar(300) NULL, UomId int NOT NULL, UomFactor decimal(19,6) NOT NULL,
        Qty decimal(19,6) NOT NULL, NeededBy date NULL, Specification nvarchar(1000) NULL, NeedLineId bigint NULL, EstimatedUnitPriceRon decimal(19,6) NULL);
    INSERT INTO @L
    SELECT LineNumber, ItemVariantId, NULLIF(LTRIM(RTRIM(Description)), N''), UomId, UomFactor, Qty, NeededBy, NULLIF(LTRIM(RTRIM(Specification)), N''), NeedLineId,
           EstimatedUnitPriceRon
    FROM OPENJSON(@Lines) WITH (LineNumber smallint, ItemVariantId int, Description nvarchar(300), UomId int, UomFactor decimal(19,6), Qty decimal(19,6), NeededBy date,
        Specification nvarchar(1000), NeedLineId bigint, EstimatedUnitPriceRon decimal(19,6));

    DECLARE @S TABLE (PartnerId int PRIMARY KEY, ContactEmail nvarchar(200) NULL, [Language] char(2) NOT NULL);
    INSERT INTO @S
    SELECT PartnerId, NULLIF(LTRIM(RTRIM(ContactEmail)), N''), ISNULL([Language], 'ro')
    FROM OPENJSON(@Suppliers) WITH (PartnerId int, ContactEmail nvarchar(200), [Language] char(2));

    IF EXISTS (SELECT 1 FROM @S AS s LEFT JOIN core.Partner AS p ON p.Id = s.PartnerId AND p.IsActive = 1 WHERE p.Id IS NULL OR p.IsSupplier = 0)
        THROW 53002, N'Un partener invitat nu există, e inactiv sau nu are rolul de furnizor.', 1;
    -- Toti cei blocati in firma, in ordinea numelui; motivul poate lipsi. Lista prea lunga pentru THROW se termina cu „…” (purch.fn_ThrowMessage).
    DECLARE @Blocked nvarchar(max) = (
        SELECT STRING_AGG(CAST(CONCAT(p.Name, N': ' + NULLIF(t.BlockReason, N''), N' (blocat în firmă)') AS nvarchar(max)), N'; ') WITHIN GROUP (ORDER BY p.Name, p.Id)
        FROM @S AS s
        JOIN purch.SupplierTerms AS t ON t.CompanyId = @CompanyId AND t.PartnerId = s.PartnerId AND t.IsBlocked = 1
        JOIN core.Partner AS p ON p.Id = s.PartnerId);
    IF @Blocked IS NOT NULL
    BEGIN
        DECLARE @BlockedMessage nvarchar(2048) = purch.fn_ThrowMessage(CONCAT(N'Furnizori invitați blocați: ', @Blocked, N'.'));
        THROW 53010, @BlockedMessage, 1;
    END;
    IF @CurrencyCode IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Currency WHERE Code = @CurrencyCode AND IsActive = 1)
        THROW 53015, N'Moneda nu există sau este inactivă.', 1;

    DECLARE @Value decimal(19,4) = ISNULL((SELECT SUM(Qty * EstimatedUnitPriceRon) FROM @L WHERE EstimatedUnitPriceRon IS NOT NULL), 0);

    BEGIN TRANSACTION;
    IF @Id IS NULL
    BEGIN
        INSERT INTO purch.Rfq (CompanyId, DocDate, TransactionTypeId, BuyerUserId, ResponseDueAt, DeliveryWarehouseId, DeliveryDate, CurrencyCode, Incoterm,
            MessageToSuppliers, [Language], EstimatedValueRon, CreatedBy)
        VALUES (@CompanyId, @DocDate, @TransactionTypeId, @BuyerUserId, @ResponseDueAt, @DeliveryWarehouseId, @DeliveryDate, @CurrencyCode, @Incoterm,
            @MessageToSuppliers, @Language, @Value, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Status tinyint = (SELECT [Status] FROM purch.Rfq WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
        IF @Status IS NULL
            THROW 53017, N'Cererea de ofertă nu există.', 1;
        IF @Status <> 1
            THROW 53102, N'Cererea de ofertă se modifică doar în ciornă.', 1;
        UPDATE purch.Rfq
        SET ResponseDueAt = @ResponseDueAt, DeliveryWarehouseId = @DeliveryWarehouseId, DeliveryDate = @DeliveryDate, CurrencyCode = @CurrencyCode, Incoterm = @Incoterm,
            MessageToSuppliers = @MessageToSuppliers, [Language] = @Language, EstimatedValueRon = @Value, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id AND (@RowVersion IS NULL OR RowVersion = @RowVersion);
        IF @@ROWCOUNT = 0
            THROW 53014, N'Cererea de ofertă a fost modificată de alt utilizator; reîncărcați datele.', 1;
    END;

    MERGE purch.RfqLine AS target
    USING @L AS source ON target.RfqId = @Id AND target.LineNumber = source.LineNumber
    WHEN MATCHED THEN
        UPDATE SET ItemVariantId = source.ItemVariantId, Description = source.Description, UomId = source.UomId, UomFactor = source.UomFactor, Qty = source.Qty,
            NeededBy = source.NeededBy, Specification = source.Specification, NeedLineId = source.NeedLineId, EstimatedUnitPriceRon = source.EstimatedUnitPriceRon
    WHEN NOT MATCHED BY TARGET THEN
        INSERT (RfqId, LineNumber, ItemVariantId, Description, UomId, UomFactor, Qty, NeededBy, Specification, NeedLineId, EstimatedUnitPriceRon)
        VALUES (@Id, source.LineNumber, source.ItemVariantId, source.Description, source.UomId, source.UomFactor, source.Qty, source.NeededBy, source.Specification,
            source.NeedLineId, source.EstimatedUnitPriceRon)
    WHEN NOT MATCHED BY SOURCE AND target.RfqId = @Id THEN DELETE;

    MERGE purch.RfqSupplier AS target
    USING @S AS source ON target.RfqId = @Id AND target.PartnerId = source.PartnerId
    WHEN MATCHED THEN UPDATE SET ContactEmail = source.ContactEmail, [Language] = source.[Language]
    WHEN NOT MATCHED BY TARGET THEN INSERT (RfqId, PartnerId, ContactEmail, [Language]) VALUES (@Id, source.PartnerId, source.ContactEmail, source.[Language])
    WHEN NOT MATCHED BY SOURCE AND target.RfqId = @Id THEN DELETE;
    COMMIT;

    SELECT @Id;
END;
GO
