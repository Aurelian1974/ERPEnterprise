CREATE OR ALTER PROCEDURE purch.usp_DeliveryNote_Save
    @Id                bigint = NULL,
    @CompanyId         int,
    @TransactionTypeId int = NULL,
    @Number            nvarchar(30) = NULL,
    @PartnerId         int,
    @DepotId           int = NULL,
    @WarehouseId       int,
    @SupplierDocNo     nvarchar(40),
    @SupplierDocDate   date,
    @ArrivedAt         datetime2(0),
    @VehicleNo         nvarchar(20) = NULL,
    @DriverName        nvarchar(100) = NULL,
    @CarrierPartnerId  int = NULL,
    @TransportUit      nvarchar(20) = NULL,
    @Notes             nvarchar(500) = NULL,
    @Lines             nvarchar(max) = NULL,
    @RowVersion        binary(8) = NULL,
    @ActorId           int
AS
BEGIN
    -- Inregistreaza sau modifica avizul furnizorului (02.04, A4 3.1, 4.1). Avizul nu are ciorna: se inregistreaza la sosire, cu numarul din seria AV dat de handler
    -- (@Number, doar la creare). @Lines = tablou JSON {LineNumber, ItemVariantId, UomId, Qty, QtyBase, SupplierItemCode, DeclaredLotCode, DeclaredExpiryDate,
    -- UnitPrice}; la modificare liniile se inlocuiesc, doar cat nu exista NIR legat (53317); antetul (masina, soferul, UIT, nota) se modifica oricand, pana la anulare.
    -- Aviz anulat sau receptionat: 53317; acelasi numar al furnizorului in acelasi an: 53316; furnizor, varianta sau UM inexistente: 53015, 53005; partener fara
    -- rol de furnizor: 53002; furnizor blocat: 53010; tranzactie lipsa: 53009; date nevalide: 53016; aviz lipsa: 53017; versiune diferita: 53014.
    -- Intoarce Id-ul, versiunea si, pe al doilea set, liniile (LineNumber, Id) pentru legaturile DELIVER.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SET @SupplierDocNo = LTRIM(RTRIM(@SupplierDocNo));
    SET @VehicleNo = NULLIF(LTRIM(RTRIM(@VehicleNo)), N'');
    SET @DriverName = NULLIF(LTRIM(RTRIM(@DriverName)), N'');
    SET @TransportUit = NULLIF(LTRIM(RTRIM(@TransportUit)), N'');
    SET @Notes = NULLIF(LTRIM(RTRIM(@Notes)), N'');
    IF @SupplierDocNo = N''
        THROW 53016, N'Numărul avizului furnizorului este obligatoriu.', 1;

    DECLARE @IsSupplier bit = (SELECT IsSupplier FROM core.Partner WHERE Id = @PartnerId AND IsActive = 1);
    IF @IsSupplier IS NULL
        THROW 53015, N'Furnizorul nu există sau este inactiv.', 1;
    IF @IsSupplier = 0
        THROW 53002, N'Partenerul nu are rolul de furnizor.', 1;
    IF @CarrierPartnerId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Partner WHERE Id = @CarrierPartnerId AND IsActive = 1)
        THROW 53015, N'Transportatorul nu există sau este inactiv.', 1;

    CREATE TABLE #Lines (LineNumber smallint NOT NULL PRIMARY KEY, ItemVariantId int NULL, UomId int NULL, Qty decimal(19,6) NULL, QtyBase decimal(19,6) NULL,
        SupplierItemCode nvarchar(100) NULL, DeclaredLotCode nvarchar(60) NULL, DeclaredExpiryDate date NULL, UnitPrice decimal(19,6) NULL);
    INSERT INTO #Lines
    SELECT LineNumber, ItemVariantId, UomId, Qty, QtyBase, NULLIF(LTRIM(RTRIM(SupplierItemCode)), N''), NULLIF(LTRIM(RTRIM(DeclaredLotCode)), N''), DeclaredExpiryDate, UnitPrice
    FROM OPENJSON(ISNULL(@Lines, N'[]')) WITH (LineNumber smallint '$.LineNumber', ItemVariantId int '$.ItemVariantId', UomId int '$.UomId', Qty decimal(19,6) '$.Qty',
        QtyBase decimal(19,6) '$.QtyBase', SupplierItemCode nvarchar(100) '$.SupplierItemCode', DeclaredLotCode nvarchar(60) '$.DeclaredLotCode',
        DeclaredExpiryDate date '$.DeclaredExpiryDate', UnitPrice decimal(19,6) '$.UnitPrice');

    DECLARE @Status tinyint, @OldPartner int;
    IF @Id IS NOT NULL
    BEGIN
        SELECT @Status = [Status], @OldPartner = PartnerId FROM purch.SupplierDeliveryNote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 53017, N'Avizul nu există.', 1;
        IF @Status IN (3, 9)
            THROW 53317, N'Avizul nu se mai poate modifica în starea lui actuală.', 1;
        IF @RowVersion IS NOT NULL AND NOT EXISTS (SELECT 1 FROM purch.SupplierDeliveryNote WHERE Id = @Id AND RowVersion = @RowVersion)
            THROW 53014, N'Avizul a fost modificat între timp; reîncărcați-l.', 1;
    END;

    IF @Lines IS NOT NULL OR @Id IS NULL
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM #Lines)
            THROW 53016, N'Avizul trebuie să aibă cel puțin o linie.', 1;
        IF EXISTS (SELECT 1 FROM #Lines WHERE ItemVariantId IS NULL OR UomId IS NULL OR Qty IS NULL OR Qty <= 0 OR QtyBase IS NULL OR QtyBase <= 0
                                           OR (UnitPrice IS NOT NULL AND UnitPrice < 0))
            THROW 53016, N'O linie a avizului are variantă, unitate de măsură sau cantitate nevalidă.', 1;
        IF EXISTS (SELECT 1 FROM #Lines AS l WHERE NOT EXISTS (SELECT 1 FROM core.ItemVariant AS v WHERE v.Id = l.ItemVariantId AND v.IsActive = 1))
            THROW 53015, N'O linie are o variantă de articol inexistentă sau inactivă.', 1;
        IF EXISTS (SELECT 1 FROM #Lines AS l
                   WHERE NOT EXISTS (SELECT 1 FROM core.ItemVariant AS v JOIN core.v_ItemUom AS iu ON iu.ItemId = v.ItemId WHERE v.Id = l.ItemVariantId AND iu.UomId = l.UomId))
            THROW 53005, N'O linie are o unitate de măsură care nu face parte din setul articolului.', 1;
    END;

    -- Acelasi numar al furnizorului, in acelasi an, la acelasi furnizor (53316); comparat dupa cheia fara spatii si cu majuscule.
    IF EXISTS (SELECT 1 FROM purch.SupplierDeliveryNote
               WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND [Status] <> 9 AND SupplierDocYear = YEAR(@SupplierDocDate)
                 AND SupplierDocKey = UPPER(REPLACE(@SupplierDocNo, N' ', N'')) AND (@Id IS NULL OR Id <> @Id))
        THROW 53316, N'Furnizorul are deja un aviz cu acest număr în acest an.', 1;

    IF @Id IS NULL
    BEGIN
        IF @TransactionTypeId IS NULL
            SELECT TOP (1) @TransactionTypeId = Id FROM core.TransactionType
            WHERE Behavior = 'DeliveryNote.Manual' AND DocumentType = 'Purchasing.SupplierDeliveryNote' AND IsActive = 1 AND (CompanyId IS NULL OR CompanyId = @CompanyId)
            ORDER BY CASE WHEN CompanyId IS NULL THEN 1 ELSE 0 END, SortOrder, Id;
        IF @TransactionTypeId IS NULL OR NOT EXISTS (SELECT 1 FROM core.TransactionType WHERE Id = @TransactionTypeId AND IsActive = 1
                                                      AND DocumentType = 'Purchasing.SupplierDeliveryNote' AND (CompanyId IS NULL OR CompanyId = @CompanyId))
            THROW 53009, N'Nu există o tranzacție activă pentru avizul furnizorului.', 1;
        IF @Number IS NULL
            THROW 53016, N'Avizul are nevoie de numărul intern din seria AV.', 1;
        IF EXISTS (SELECT 1 FROM purch.SupplierTerms WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND IsBlocked = 1)
            THROW 53010, N'Furnizorul este blocat pentru comenzi noi.', 1;

        INSERT INTO purch.SupplierDeliveryNote (CompanyId, Number, TransactionTypeId, PartnerId, DepotId, WarehouseId, SupplierDocNo, SupplierDocDate, ArrivedAt, VehicleNo,
            DriverName, CarrierPartnerId, TransportUit, [Status], Notes, CreatedBy)
        VALUES (@CompanyId, @Number, @TransactionTypeId, @PartnerId, @DepotId, @WarehouseId, @SupplierDocNo, @SupplierDocDate, @ArrivedAt, @VehicleNo,
            @DriverName, @CarrierPartnerId, @TransportUit, 1, @Notes, @ActorId);
        SET @Id = SCOPE_IDENTITY();
        EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.SupplierDeliveryNote', @DocumentId = @Id,
            @FromStatus = NULL, @ToStatus = 1, @Reason = NULL, @UserId = @ActorId;
    END
    ELSE
    BEGIN
        IF @PartnerId <> @OldPartner
            THROW 53317, N'Furnizorul unui aviz înregistrat nu se schimbă.', 1;
        UPDATE purch.SupplierDeliveryNote
        SET DepotId = @DepotId, WarehouseId = @WarehouseId, SupplierDocNo = @SupplierDocNo, SupplierDocDate = @SupplierDocDate, ArrivedAt = @ArrivedAt, VehicleNo = @VehicleNo,
            DriverName = @DriverName, CarrierPartnerId = @CarrierPartnerId, TransportUit = @TransportUit, Notes = @Notes, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        WHERE Id = @Id;

        IF @Lines IS NOT NULL
        BEGIN
            -- Liniile se inlocuiesc doar cat nu exista legaturi spre NIR (53317) si doar la avizul manual (cel din comanda are legaturile DELIVER ale liniilor lui).
            IF EXISTS (SELECT 1 FROM core.DocumentLink AS d JOIN purch.SupplierDeliveryNoteLine AS l ON l.Id = d.SourceLineId
                       WHERE d.SourceDocumentType = 'Purchasing.SupplierDeliveryNote' AND l.NoteId = @Id AND d.State IN (1, 2))
                THROW 53317, N'Avizul are NIR legat; liniile lui nu se mai modifică.', 1;
            IF EXISTS (SELECT 1 FROM core.DocumentLink WHERE DestDocumentType = 'Purchasing.SupplierDeliveryNote' AND DestDocumentId = @Id AND State IN (1, 2))
                THROW 53317, N'Avizul e preluat din comandă; liniile lui nu se modifică (anulați avizul și înregistrați altul).', 1;
            DELETE FROM purch.SupplierDeliveryNoteLine WHERE NoteId = @Id;
        END;
    END;

    IF @Lines IS NOT NULL OR @Status IS NULL
        INSERT INTO purch.SupplierDeliveryNoteLine (NoteId, LineNumber, ItemVariantId, UomId, Qty, QtyBase, SupplierItemCode, DeclaredLotCode, DeclaredExpiryDate, UnitPrice, CreatedBy)
        SELECT @Id, LineNumber, ItemVariantId, UomId, Qty, QtyBase, SupplierItemCode, DeclaredLotCode, DeclaredExpiryDate, UnitPrice, @ActorId FROM #Lines;

    SELECT Id, RowVersion FROM purch.SupplierDeliveryNote WHERE Id = @Id;
    SELECT LineNumber, Id AS LineId FROM purch.SupplierDeliveryNoteLine WHERE NoteId = @Id ORDER BY LineNumber;
END;
