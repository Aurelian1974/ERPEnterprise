CREATE OR ALTER PROCEDURE purch.usp_SupplierTerms_Save
    @CompanyId                       int,
    @PartnerId                       int,
    @CurrencyCode                    char(3),
    @PaymentTermDays                 smallint,
    @PaymentMethodId                 int = NULL,
    @LeadTimeDays                    smallint,
    @MinOrderAmount                  decimal(19,4) = NULL,
    @Incoterm                        char(3) = NULL,
    @IncotermPlace                   nvarchar(100) = NULL,
    @TransportModeCode               char(1) = NULL,
    @TransactionNatureCode           varchar(3) = NULL,
    @DefaultWarehouseId              int = NULL,
    @BuyerUserId                     int = NULL,
    @DefaultOrderTransactionTypeId   int = NULL,
    @DefaultReceiptTransactionTypeId int = NULL,
    @DefaultInvoiceTransactionTypeId int = NULL,
    @OrderChannel                    tinyint,
    @OrderEmail                      nvarchar(200) = NULL,
    @RequiresOrder                   tinyint = NULL,
    @ReceiptTolerancePct             decimal(9,4) = NULL,
    @ReceiptMinShelfLifePct          decimal(9,4) = NULL,
    @IsBlocked                       bit,
    @BlockReason                     nvarchar(300) = NULL,
    @IsCritical                      bit,
    @Rating                          tinyint = NULL,
    @Notes                           nvarchar(1000) = NULL,
    @RowVersion                      binary(8) = NULL,
    @ActorId                         int,
    @ConfirmationRequired            bit = NULL,
    @AutoEmailSupplier               bit = 1,
    @DefaultItemVariantId            int = NULL
AS
BEGIN
    -- Conditiile furnizorului (02.04, A1 3.4). RowVersion NULL = prima salvare (daca exista deja un rand: 53014); altfel versiunea trebuie sa fie cea
    -- curenta (53014). Furnizorul trebuie sa aiba rolul de furnizor (53002); moneda activa, utilizatorul si tranzactiile existente (53015);
    -- motiv obligatoriu la blocare (53016). Articolul implicit al facturilor (A1 4.3, R312) e activ (53015) si nestocabil (53016).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    -- Nomenclatoarele INS (02.04 A6 3.7): termenul de livrare, natura tranzactiei si modul de transport din tabelele Nucleului, active.
    IF (@Incoterm IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.DeliveryTerm WHERE Code = @Incoterm AND IsActive = 1))
       OR (@TransportModeCode IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.TransportMode WHERE Code = @TransportModeCode AND IsActive = 1))
       OR (@TransactionNatureCode IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.TransactionNature WHERE Code = @TransactionNatureCode AND IsActive = 1))
        THROW 50021, N'Termenul de livrare, natura tranzacției sau modul de transport nu există în nomenclatoarele INS active.', 1;

    DECLARE @IsSupplier bit = (SELECT IsSupplier FROM core.Partner WHERE Id = @PartnerId AND IsActive = 1);
    IF @IsSupplier IS NULL
        THROW 53015, N'Furnizorul nu există sau este inactiv.', 1;
    IF @IsSupplier = 0
        THROW 53002, N'Partenerul nu are rolul de furnizor.', 1;

    IF NOT EXISTS (SELECT 1 FROM core.Currency WHERE Code = @CurrencyCode AND IsActive = 1)
        THROW 53015, N'Moneda nu există sau este inactivă.', 1;

    IF @BuyerUserId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.[User] WHERE Id = @BuyerUserId AND IsActive = 1)
        THROW 53015, N'Achizitorul nu există sau este inactiv.', 1;

    -- Fiecare tranzactie implicita e activa, a firmei (sau de sistem) si pe tipul ei de document: comanda, NIR, factura.
    IF EXISTS (SELECT 1 FROM (VALUES (@DefaultOrderTransactionTypeId, 'Purchasing.PurchaseOrder'), (@DefaultReceiptTransactionTypeId, 'Purchasing.GoodsReceipt'),
                                     (@DefaultInvoiceTransactionTypeId, 'Purchasing.SupplierInvoice')) AS v (Id, DocumentType)
               WHERE v.Id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.TransactionType AS t WHERE t.Id = v.Id AND t.IsActive = 1
                                                        AND t.DocumentType = v.DocumentType AND (t.CompanyId IS NULL OR t.CompanyId = @CompanyId)))
        THROW 53015, N'O tranzacție aleasă nu există, este inactivă, aparține altei firme sau nu este pentru tipul ei de document.', 1;

    IF @DefaultItemVariantId IS NOT NULL
    BEGIN
        DECLARE @DefaultIsStockable bit = (SELECT i.IsStockable FROM core.ItemVariant AS v JOIN core.Item AS i ON i.Id = v.ItemId
                                           WHERE v.Id = @DefaultItemVariantId AND v.IsActive = 1 AND i.IsActive = 1);
        IF @DefaultIsStockable IS NULL
            THROW 53015, N'Articolul implicit al facturilor nu există sau este inactiv.', 1;
        IF @DefaultIsStockable = 1
            THROW 53016, N'Articolul implicit al facturilor poate fi numai un serviciu sau o cheltuială, nu un articol de stoc.', 1;
    END;

    IF @IsBlocked = 1 AND NULLIF(LTRIM(RTRIM(@BlockReason)), N'') IS NULL
        THROW 53016, N'Motivul blocării este obligatoriu.', 1;

    IF @IsBlocked = 0
        SET @BlockReason = NULL;

    DECLARE @Id int = (SELECT Id FROM purch.SupplierTerms WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId);

    IF @Id IS NULL
    BEGIN
        IF @RowVersion IS NOT NULL
            THROW 53017, N'Condițiile furnizorului nu există.', 1;

        INSERT INTO purch.SupplierTerms (CompanyId, PartnerId, CurrencyCode, PaymentTermDays, PaymentMethodId, LeadTimeDays, MinOrderAmount, Incoterm,
            IncotermPlace, TransportModeCode, TransactionNatureCode, DefaultWarehouseId, BuyerUserId, DefaultOrderTransactionTypeId,
            DefaultReceiptTransactionTypeId, DefaultInvoiceTransactionTypeId, OrderChannel, OrderEmail, RequiresOrder, ReceiptTolerancePct,
            ReceiptMinShelfLifePct, IsBlocked, BlockReason, IsCritical, Rating, Notes, ConfirmationRequired, AutoEmailSupplier, DefaultItemVariantId, CreatedBy)
        VALUES (@CompanyId, @PartnerId, @CurrencyCode, @PaymentTermDays, @PaymentMethodId, @LeadTimeDays, @MinOrderAmount, @Incoterm,
            @IncotermPlace, @TransportModeCode, @TransactionNatureCode, @DefaultWarehouseId, @BuyerUserId, @DefaultOrderTransactionTypeId,
            @DefaultReceiptTransactionTypeId, @DefaultInvoiceTransactionTypeId, @OrderChannel, @OrderEmail, @RequiresOrder, @ReceiptTolerancePct,
            @ReceiptMinShelfLifePct, @IsBlocked, @BlockReason, @IsCritical, @Rating, @Notes, @ConfirmationRequired, @AutoEmailSupplier, @DefaultItemVariantId, @ActorId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        UPDATE purch.SupplierTerms
        SET CurrencyCode = @CurrencyCode, PaymentTermDays = @PaymentTermDays, PaymentMethodId = @PaymentMethodId, LeadTimeDays = @LeadTimeDays,
            MinOrderAmount = @MinOrderAmount, Incoterm = @Incoterm, IncotermPlace = @IncotermPlace, TransportModeCode = @TransportModeCode,
            TransactionNatureCode = @TransactionNatureCode, DefaultWarehouseId = @DefaultWarehouseId, BuyerUserId = @BuyerUserId,
            DefaultOrderTransactionTypeId = @DefaultOrderTransactionTypeId, DefaultReceiptTransactionTypeId = @DefaultReceiptTransactionTypeId,
            DefaultInvoiceTransactionTypeId = @DefaultInvoiceTransactionTypeId, OrderChannel = @OrderChannel, OrderEmail = @OrderEmail,
            RequiresOrder = @RequiresOrder, ReceiptTolerancePct = @ReceiptTolerancePct, ReceiptMinShelfLifePct = @ReceiptMinShelfLifePct,
            IsBlocked = @IsBlocked, BlockReason = @BlockReason, IsCritical = @IsCritical, Rating = @Rating, Notes = @Notes,
            ConfirmationRequired = @ConfirmationRequired, AutoEmailSupplier = @AutoEmailSupplier, DefaultItemVariantId = @DefaultItemVariantId,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        WHERE Id = @Id AND RowVersion = @RowVersion;

        IF @@ROWCOUNT = 0
            THROW 53014, N'Condițiile au fost modificate de alt utilizator; reîncărcați datele.', 1;
    END;

    SELECT Id, RowVersion FROM purch.SupplierTerms WHERE Id = @Id;
END;
