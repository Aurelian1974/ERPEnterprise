CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrder_Save
    @Id                   bigint = NULL,
    @CompanyId            int,
    @TransactionTypeId    int = NULL,
    @DocDate              date,
    @PartnerId            int,
    @BuyerUserId          int,
    @CurrencyCode         char(3),
    @PaymentTermDays      smallint,
    @AdvancePct           decimal(9,4),
    @Incoterm             char(3) = NULL,
    @IncotermPlace        nvarchar(100) = NULL,
    @TransportModeCode    char(1) = NULL,
    @DeliveryWarehouseId  int = NULL,
    @RequestedDate        date,
    @DeliveryDate         date,
    @SupplierEmail        nvarchar(200) = NULL,
    @Language             char(2) = 'ro',
    @NoteToSupplier       nvarchar(1000) = NULL,
    @InternalNote         nvarchar(1000) = NULL,
    @ConfirmationRequired bit,
    @NetAmount            decimal(19,4),
    @VatAmount            decimal(19,4),
    @TotalAmount          decimal(19,4),
    @NetAmountRon         decimal(19,4),
    @Lines                nvarchar(max),
    @RowVersion           binary(8) = NULL,
    @ActorId              int
AS
BEGIN
    -- Salveaza o comanda la furnizor (02.04, A3 3, 4.1) cu toate liniile si livrarile ei; liniile si livrarile se inlocuiesc integral.
    -- @Lines = tablou JSON de linii {LineNumber, ItemVariantId, UomId, Qty, QtyBase, UnitPrice, DiscountPct, PriceSource, PriceListLineId, ProposedUnitPrice,
    -- PriceReason, VatRateId, NetAmount, SupplierItemCode, CostCenterId, ProjectId, Schedules: [{Seq, RequestedDate, Qty}]}; valorile le calculeaza handlerul (SP-13).
    -- Se editeaza ciorna; o comanda aprobata, netrimisa, revine in ciorna la modificare (A3 3.2). Alte stari: 53201. Furnizor, moneda, achizitor, varianta
    -- sau centru de cost inexistente: 53015; partener fara rol de furnizor: 53002; furnizor blocat: 53010; linie fara varianta: 53202; UM in afara setului
    -- articolului: 53005; pret manual peste cel propus, peste toleranta, fara motiv: 53204; suma livrarilor diferita de cantitatea liniei: 53207;
    -- furnizor, moneda sau gestiune schimbate dupa aprobare: 53210; tranzactie lipsa: 53009; date nevalide: 53016; comanda lipseste: 53017; versiune
    -- diferita: 53014. Gestiunea e optionala (NIR-urile o aleg); data ei (53212) o verifica handlerul prin Stocuri. Data de livrare = data comenzii +
    -- termenul de livrare al furnizorului, calculata de handler.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    -- Nomenclatoarele INS (02.04 A6 3.7): termenul de livrare si modul de transport din tabelele Nucleului, active.
    IF (@Incoterm IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.DeliveryTerm WHERE Code = @Incoterm AND IsActive = 1))
       OR (@TransportModeCode IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.TransportMode WHERE Code = @TransportModeCode AND IsActive = 1))
        THROW 50021, N'Termenul de livrare sau modul de transport nu există în nomenclatoarele INS active.', 1;

    SET @IncotermPlace = NULLIF(LTRIM(RTRIM(@IncotermPlace)), N'');
    SET @SupplierEmail = NULLIF(LTRIM(RTRIM(@SupplierEmail)), N'');
    SET @NoteToSupplier = NULLIF(LTRIM(RTRIM(@NoteToSupplier)), N'');
    SET @InternalNote = NULLIF(LTRIM(RTRIM(@InternalNote)), N'');

    IF @RequestedDate < @DocDate OR @DeliveryDate < @DocDate OR @AdvancePct NOT BETWEEN 0 AND 100 OR @PaymentTermDays < 0 OR @Language NOT IN ('ro', 'en')
        THROW 53016, N'Data cerută, termenul de plată, avansul sau limba comenzii nu sunt valide.', 1;

    DECLARE @IsSupplier bit = (SELECT IsSupplier FROM core.Partner WHERE Id = @PartnerId AND IsActive = 1);
    IF @IsSupplier IS NULL
        THROW 53015, N'Furnizorul nu există sau este inactiv.', 1;
    IF @IsSupplier = 0
        THROW 53002, N'Partenerul nu are rolul de furnizor.', 1;
    IF EXISTS (SELECT 1 FROM purch.SupplierTerms WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND IsBlocked = 1)
        THROW 53010, N'Furnizorul este blocat pentru comenzi noi.', 1;
    IF NOT EXISTS (SELECT 1 FROM core.Currency WHERE Code = @CurrencyCode AND IsActive = 1)
        THROW 53015, N'Moneda nu există sau este inactivă.', 1;
    IF NOT EXISTS (SELECT 1 FROM core.[User] WHERE Id = @BuyerUserId AND IsActive = 1)
        THROW 53015, N'Achizitorul nu există sau este inactiv.', 1;

    CREATE TABLE #Lines (
        LineNumber smallint NOT NULL PRIMARY KEY, ItemVariantId int NULL, UomId int NULL, Qty decimal(19,6) NULL, QtyBase decimal(19,6) NULL, UnitPrice decimal(19,6) NULL,
        DiscountPct decimal(9,4) NOT NULL, PriceSource tinyint NOT NULL, PriceListLineId int NULL, ProposedUnitPrice decimal(19,6) NULL, PriceReason nvarchar(500) NULL,
        VatRateId int NULL, NetAmount decimal(19,4) NULL, SupplierItemCode nvarchar(100) NULL, CostCenterId int NULL, ProjectId int NULL, Schedules nvarchar(max) NULL);
    INSERT INTO #Lines
    SELECT LineNumber, ItemVariantId, UomId, Qty, QtyBase, UnitPrice, ISNULL(DiscountPct, 0), ISNULL(PriceSource, 5), PriceListLineId, ProposedUnitPrice,
           NULLIF(LTRIM(RTRIM(PriceReason)), N''), VatRateId, NetAmount, NULLIF(LTRIM(RTRIM(SupplierItemCode)), N''), CostCenterId, ProjectId, Schedules
    FROM OPENJSON(ISNULL(@Lines, N'[]')) WITH (
        LineNumber smallint '$.LineNumber', ItemVariantId int '$.ItemVariantId', UomId int '$.UomId', Qty decimal(19,6) '$.Qty', QtyBase decimal(19,6) '$.QtyBase',
        UnitPrice decimal(19,6) '$.UnitPrice', DiscountPct decimal(9,4) '$.DiscountPct', PriceSource tinyint '$.PriceSource', PriceListLineId int '$.PriceListLineId',
        ProposedUnitPrice decimal(19,6) '$.ProposedUnitPrice', PriceReason nvarchar(500) '$.PriceReason', VatRateId int '$.VatRateId', NetAmount decimal(19,4) '$.NetAmount',
        SupplierItemCode nvarchar(100) '$.SupplierItemCode', CostCenterId int '$.CostCenterId', ProjectId int '$.ProjectId', Schedules nvarchar(max) '$.Schedules' AS JSON);

    IF NOT EXISTS (SELECT 1 FROM #Lines)
        THROW 53016, N'Comanda trebuie să aibă cel puțin o linie.', 1;
    IF EXISTS (SELECT 1 FROM #Lines WHERE ItemVariantId IS NULL)
        THROW 53202, N'O linie nu are variantă de articol.', 1;
    IF EXISTS (SELECT 1 FROM #Lines WHERE UomId IS NULL OR Qty IS NULL OR Qty <= 0 OR QtyBase IS NULL OR QtyBase <= 0 OR UnitPrice IS NULL OR UnitPrice < 0
                                       OR DiscountPct NOT BETWEEN 0 AND 100 OR PriceSource NOT IN (1, 2, 3, 4, 5) OR VatRateId IS NULL OR NetAmount IS NULL)
        THROW 53016, N'O linie are cantitate, preț, reducere, sursă de preț sau cotă de TVA nevalide.', 1;
    IF EXISTS (SELECT 1 FROM #Lines AS l WHERE NOT EXISTS (SELECT 1 FROM core.ItemVariant AS v WHERE v.Id = l.ItemVariantId AND v.IsActive = 1))
        THROW 53015, N'O linie are o variantă de articol inexistentă sau inactivă.', 1;
    IF EXISTS (SELECT 1 FROM #Lines AS l
               WHERE NOT EXISTS (SELECT 1 FROM core.ItemVariant AS v JOIN core.v_ItemUom AS iu ON iu.ItemId = v.ItemId WHERE v.Id = l.ItemVariantId AND iu.UomId = l.UomId))
        THROW 53005, N'O linie are o unitate de măsură care nu face parte din setul articolului.', 1;
    IF EXISTS (SELECT 1 FROM #Lines AS l WHERE l.CostCenterId IS NOT NULL AND NOT EXISTS
                  (SELECT 1 FROM core.DimensionValue AS d WHERE d.Id = l.CostCenterId AND d.CompanyId = @CompanyId AND d.DimensionType = 'COST_CENTER' AND d.IsActive = 1))
       OR EXISTS (SELECT 1 FROM #Lines AS l WHERE l.ProjectId IS NOT NULL AND NOT EXISTS
                  (SELECT 1 FROM core.DimensionValue AS d WHERE d.Id = l.ProjectId AND d.CompanyId = @CompanyId AND d.DimensionType = 'PROJECT' AND d.IsActive = 1))
        THROW 53015, N'Un centru de cost sau un proiect al unei linii nu există în firmă.', 1;

    -- Pretul manual peste cel propus, peste toleranta firmei, cere motiv (A3 3.3, 53204).
    DECLARE @TolPct decimal(9,4) = ISNULL((SELECT PriceVarianceTolerancePct FROM purch.PurchaseSettings WHERE CompanyId = @CompanyId), 0);
    IF EXISTS (SELECT 1 FROM #Lines WHERE PriceSource = 5 AND ProposedUnitPrice IS NOT NULL AND UnitPrice > ProposedUnitPrice * (1 + @TolPct / 100.0) AND PriceReason IS NULL)
        THROW 53204, N'Prețul introdus manual depășește prețul propus peste toleranță; precizați motivul.', 1;

    -- Livrarile: cel putin una pe linie, cu suma egala cu cantitatea liniei (53207); fara livrari, o livrare unica la data ceruta din antet.
    CREATE TABLE #Schedules (LineNumber smallint NOT NULL, Seq smallint NOT NULL, RequestedDate date NOT NULL, Qty decimal(19,6) NOT NULL, PRIMARY KEY (LineNumber, Seq));
    INSERT INTO #Schedules (LineNumber, Seq, RequestedDate, Qty)
    SELECT l.LineNumber, ISNULL(s.Seq, 1), ISNULL(s.RequestedDate, @RequestedDate), ISNULL(s.Qty, l.Qty)
    FROM #Lines AS l
    OUTER APPLY OPENJSON(l.Schedules) WITH (Seq smallint '$.Seq', RequestedDate date '$.RequestedDate', Qty decimal(19,6) '$.Qty') AS s;
    IF EXISTS (SELECT 1 FROM #Schedules WHERE Qty <= 0 OR RequestedDate < @DocDate)
        THROW 53016, N'O livrare are cantitate sau dată nevalidă.', 1;
    IF EXISTS (SELECT 1 FROM #Lines AS l WHERE l.Qty <> (SELECT SUM(s.Qty) FROM #Schedules AS s WHERE s.LineNumber = l.LineNumber))
        THROW 53207, N'Suma livrărilor unei linii diferă de cantitatea liniei.', 1;

    IF @Id IS NULL
    BEGIN
        IF @TransactionTypeId IS NULL
            SELECT TOP (1) @TransactionTypeId = Id FROM core.TransactionType
            WHERE Behavior = 'PurchaseOrder.Manual' AND DocumentType = 'Purchasing.PurchaseOrder' AND IsActive = 1 AND (CompanyId IS NULL OR CompanyId = @CompanyId)
            ORDER BY CASE WHEN CompanyId IS NULL THEN 1 ELSE 0 END, SortOrder, Id;
        IF @TransactionTypeId IS NULL OR NOT EXISTS (SELECT 1 FROM core.TransactionType WHERE Id = @TransactionTypeId AND IsActive = 1
                                                      AND DocumentType = 'Purchasing.PurchaseOrder' AND (CompanyId IS NULL OR CompanyId = @CompanyId))
            THROW 53009, N'Nu există o tranzacție activă pentru comanda la furnizor.', 1;

        INSERT INTO purch.PurchaseOrder (CompanyId, DocDate, TransactionTypeId, PartnerId, BuyerUserId, CurrencyCode, PaymentTermDays, AdvancePct, Incoterm, IncotermPlace,
            TransportModeCode, DeliveryWarehouseId, RequestedDate, DeliveryDate, SupplierEmail, [Language], NoteToSupplier, InternalNote, [Status], ConfirmationRequired,
            NetAmount, VatAmount, TotalAmount, NetAmountRon, CreatedBy)
        VALUES (@CompanyId, @DocDate, @TransactionTypeId, @PartnerId, @BuyerUserId, @CurrencyCode, @PaymentTermDays, @AdvancePct, @Incoterm, @IncotermPlace,
            @TransportModeCode, @DeliveryWarehouseId, @RequestedDate, @DeliveryDate, @SupplierEmail, @Language, @NoteToSupplier, @InternalNote, 1, @ConfirmationRequired,
            @NetAmount, @VatAmount, @TotalAmount, @NetAmountRon, @ActorId);
        SET @Id = SCOPE_IDENTITY();
        EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.PurchaseOrder', @DocumentId = @Id,
            @FromStatus = NULL, @ToStatus = 1, @Reason = NULL, @UserId = @ActorId;
    END
    ELSE
    BEGIN
        DECLARE @Status tinyint, @OldPartner int, @OldCurrency char(3), @OldWarehouse int;
        SELECT @Status = [Status], @OldPartner = PartnerId, @OldCurrency = CurrencyCode, @OldWarehouse = DeliveryWarehouseId
        FROM purch.PurchaseOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 53017, N'Comanda nu există.', 1;
        IF @Status NOT IN (1, 5)
            THROW 53201, N'Comanda nu se mai poate modifica în starea ei actuală.', 1;
        IF @Status = 5 AND (@PartnerId <> @OldPartner OR @CurrencyCode <> @OldCurrency OR ISNULL(@DeliveryWarehouseId, 0) <> ISNULL(@OldWarehouse, 0))
            THROW 53210, N'Furnizorul, moneda și gestiunea nu se schimbă după aprobare; anulați comanda și faceți una nouă.', 1;

        UPDATE purch.PurchaseOrder
        SET DocDate = @DocDate, PartnerId = @PartnerId, BuyerUserId = @BuyerUserId, CurrencyCode = @CurrencyCode, PaymentTermDays = @PaymentTermDays,
            AdvancePct = @AdvancePct, Incoterm = @Incoterm, IncotermPlace = @IncotermPlace, TransportModeCode = @TransportModeCode,
            DeliveryWarehouseId = @DeliveryWarehouseId, RequestedDate = @RequestedDate, DeliveryDate = @DeliveryDate, SupplierEmail = @SupplierEmail, [Language] = @Language,
            NoteToSupplier = @NoteToSupplier, InternalNote = @InternalNote, ConfirmationRequired = @ConfirmationRequired, NetAmount = @NetAmount,
            VatAmount = @VatAmount, TotalAmount = @TotalAmount, NetAmountRon = @NetAmountRon,
            [Status] = 1, RequiredLevel = 0, CurrentLevel = 0, ApprovedNetAmountRon = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        WHERE Id = @Id AND RowVersion = @RowVersion;
        IF @@ROWCOUNT = 0
            THROW 53014, N'Comanda a fost modificată de alt utilizator; reîncărcați datele.', 1;
        IF @Status = 5
            EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.PurchaseOrder', @DocumentId = @Id,
                @FromStatus = 5, @ToStatus = 1, @Reason = N'Modificată după aprobare', @UserId = @ActorId;

        DELETE s FROM purch.PurchaseOrderSchedule AS s JOIN purch.PurchaseOrderLine AS l ON l.Id = s.LineId WHERE l.OrderId = @Id;
        DELETE FROM purch.PurchaseOrderLine WHERE OrderId = @Id;
    END;

    DECLARE @Created TABLE (LineId bigint NOT NULL, LineNumber smallint NOT NULL);
    INSERT INTO purch.PurchaseOrderLine (OrderId, LineNumber, ItemVariantId, UomId, Qty, QtyBase, UnitPrice, DiscountPct, PriceSource, PriceListLineId, ProposedUnitPrice,
        PriceReason, VatRateId, NetAmount, SupplierItemCode, CostCenterId, ProjectId, CreatedBy)
    OUTPUT inserted.Id, inserted.LineNumber INTO @Created (LineId, LineNumber)
    SELECT @Id, LineNumber, ItemVariantId, UomId, Qty, QtyBase, UnitPrice, DiscountPct, PriceSource, PriceListLineId, ProposedUnitPrice, PriceReason, VatRateId, NetAmount,
           SupplierItemCode, CostCenterId, ProjectId, @ActorId
    FROM #Lines;

    INSERT INTO purch.PurchaseOrderSchedule (LineId, Seq, RequestedDate, Qty, CreatedBy)
    SELECT c.LineId, s.Seq, s.RequestedDate, s.Qty, @ActorId
    FROM #Schedules AS s JOIN @Created AS c ON c.LineNumber = s.LineNumber;

    SELECT Id, RowVersion FROM purch.PurchaseOrder WHERE Id = @Id;
END;
