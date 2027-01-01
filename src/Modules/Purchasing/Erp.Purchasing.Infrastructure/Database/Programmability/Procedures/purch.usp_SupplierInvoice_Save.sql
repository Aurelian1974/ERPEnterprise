CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_Save
    @Id                  bigint = NULL,
    @CompanyId           int,
    @DocKind             tinyint,
    @TransactionTypeId   int,
    @PartnerId           int,
    @SupplierDocNo       nvarchar(40),
    @DocumentDate        date,
    @ReceivedDate        date = NULL,
    @AccountingDate      date,
    @CurrencyCode        char(3),
    @ExchangeRate        decimal(19,8),
    @ExchangeRateDate    date = NULL,
    @IsVatOnCollection   bit,
    @EInvoiceStatus      tinyint,
    @EInvoiceIndexNo     nvarchar(40) = NULL,
    @SupplierTotalAmount decimal(19,4) = NULL,
    @CostCenterId        int = NULL,
    @ProjectId           int = NULL,
    @WarehouseId         int = NULL,
    @ReversedInvoiceId   bigint = NULL,
    @Notes               nvarchar(500) = NULL,
    @NetAmount           decimal(19,4),
    @VatAmount           decimal(19,4),
    @NetAmountRon        decimal(19,4),
    @VatAmountRon        decimal(19,4),
    @Lines               nvarchar(max),
    @Vat                 nvarchar(max),
    @Schedule            nvarchar(max),
    @RowVersion          binary(8) = NULL,
    @Splits              nvarchar(max) = NULL,
    @AdvanceOrderId      bigint = NULL,
    @CreditReason        tinyint = NULL,
    @ActorId             int
AS
BEGIN
    -- Salveaza factura de furnizor in ciorna (02.04, A5 3.2–3.4, 4.2, 4.3). @Lines = JSON {LineNumber, LineKind, ItemVariantId, UomId, UomFactor, Qty, QtyBase, UnitPrice,
    -- DiscountPct, NetAmount, NetAmountRon, VatRateId, VatOperationType, DeductiblePct, VatAmount, VatAmountRon, ReceiptVatAmountRon, CostCenterId, ProjectId,
    -- SourceDocumentType, SourceDocumentId, SourceLineId, Notes}; @Vat = JSON pe cota {VatRateId, VatOperationType, BaseAmount, VatCalculated, VatDocument, VatAmount};
    -- @Schedule = JSON {Seq, DueDate, Amount}. Valorile le calculeaza handlerul (SP-13); liniile, cotele si scadentele se inlocuiesc integral. Numarul furnizorului e obligatoriu,
    -- dublura (acelasi numar normalizat, furnizor, tip, an fiscal, fara facturile anulate si stornarile interne): 53401. Factura care nu e ciorna: 53403; linie fara
    -- varianta: 53404; data in viitor sau data contabila inaintea datei facturii: 53416; furnizor inactiv sau fara rol: 53407; lipsa: 53017; versiune diferita: 53014;
    -- centru de cost sau proiect al altei firme (antet, linii, repartizari): 53015. @WarehouseId (factura cu receptie, 4.3): gestiunea firmei, verificata de handler.
    -- @AdvanceOrderId: comanda facturii de avans (A5.3, 4.9; doar la creare); linia de regularizare poarta AdvanceInvoiceId (factura de avans a firmei, 53016).
    -- @Splits = JSON {LineNumber, CostCenterId, ProjectId, Pct, Amount, AmountRon} (A5.2, repartizarea liniilor; sumele le verifica handlerul, 53408). Potrivirile ciornei
    -- se sterg odata cu liniile (handlerul le recalculeaza dupa salvare).
    -- Ciorna modificata dupa decizia aprobatorului isi pierde aprobarea (ApprovalStatus = 0 nu e ceruta): decizia era pe continutul dinainte (A5 4.5; ca la comanda, A3).
    -- @CreditReason: motivul notei de credit din factura (A5 4.11): 1 = facturat in plus, 2 = se refactureaza (pe linii venite din NIR, R210), 3 = reducere de pret
    -- (R212); NULL la celelalte documente si la nota fara linii din NIR. Regulile motivului (cand e obligatoriu, limitele pe cantitate) sunt ale handlerului; aici numai valoarea: 53423.
    -- Cifrele: @DocKind 1 = factura, 2 = factura de avans, 3 = nota de credit / storno; @EInvoiceStatus 0 = furnizor scutit de e-Factura, 4 = primita din SPV,
    -- 5 = neprimita; LineKind 1 = marfa, 2 = serviciu, 3 = cost de achizitie, 4 = regularizare de avans, 5 = garantie SGR, 6 = taxe vamale refacturate;
    -- NonStockAssetKind 0 = linie obisnuita, 1 = mijloc fix, 2 = investitie in curs; [Status] 1 = ciorna (singura care se salveaza), 4 = stornata, 9 = anulata
    -- (ultimele doua nu intra la dublura); IsInternalReversal 0 = document primit de la furnizor (nu stornarea interna).
    -- Intoarce Id-ul si versiunea, iar pe al doilea set liniile (LineNumber, Id).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SET @SupplierDocNo = NULLIF(LTRIM(RTRIM(@SupplierDocNo)), N'');
    SET @Notes = NULLIF(LTRIM(RTRIM(@Notes)), N'');
    IF @SupplierDocNo IS NULL
        THROW 53016, N'Numărul facturii furnizorului este obligatoriu.', 1;
    IF @DocKind NOT IN (1, 2, 3) OR @ExchangeRate IS NULL OR @ExchangeRate <= 0 OR @EInvoiceStatus NOT IN (0, 4, 5)
        THROW 53016, N'Tipul documentului, cursul sau starea e-Factura nu sunt valide.', 1;
    IF @AccountingDate < @DocumentDate
        THROW 53416, N'Data contabilă nu poate fi înaintea datei facturii.', 1;

    IF NOT EXISTS (SELECT 1 FROM core.Partner WHERE Id = @PartnerId AND IsActive = 1 AND IsSupplier = 1)
        THROW 53407, N'Furnizorul nu există, este inactiv sau nu are rolul de furnizor.', 1;

    CREATE TABLE #Lines (
        LineNumber smallint NOT NULL PRIMARY KEY, LineKind tinyint NOT NULL, ItemVariantId int NULL, UomId int NOT NULL, UomFactor decimal(19,6) NOT NULL,
        Qty decimal(19,6) NOT NULL, QtyBase decimal(19,6) NOT NULL, UnitPrice decimal(19,6) NOT NULL, DiscountPct decimal(9,4) NOT NULL, NetAmount decimal(19,4) NOT NULL,
        NetAmountRon decimal(19,4) NOT NULL, VatRateId int NOT NULL, VatOperationType varchar(10) NOT NULL, DeductiblePct decimal(5,2) NOT NULL, VatAmount decimal(19,4) NOT NULL,
        VatAmountRon decimal(19,4) NOT NULL, ReceiptVatAmountRon decimal(19,4) NOT NULL, CostCenterId int NULL, ProjectId int NULL, SourceDocumentType varchar(40) NULL,
        SourceDocumentId bigint NULL, SourceLineId bigint NULL, Notes nvarchar(500) NULL, AdvanceInvoiceId bigint NULL, NonStockAssetKind tinyint NOT NULL,
        ReceiptNetAmountRon decimal(19,4) NOT NULL);
    INSERT INTO #Lines
    SELECT LineNumber, LineKind, ItemVariantId, UomId, UomFactor, Qty, QtyBase, UnitPrice, ISNULL(DiscountPct, 0), NetAmount, NetAmountRon, VatRateId, VatOperationType,
           ISNULL(DeductiblePct, 100), VatAmount, VatAmountRon, ISNULL(ReceiptVatAmountRon, 0), CostCenterId, ProjectId, SourceDocumentType, SourceDocumentId, SourceLineId,
           NULLIF(LTRIM(RTRIM(Notes)), N''), AdvanceInvoiceId, ISNULL(NonStockAssetKind, 0), ISNULL(ReceiptNetAmountRon, 0)
    FROM OPENJSON(@Lines) WITH (LineNumber smallint, LineKind tinyint, ItemVariantId int, UomId int, UomFactor decimal(19,6), Qty decimal(19,6), QtyBase decimal(19,6),
        UnitPrice decimal(19,6), DiscountPct decimal(9,4), NetAmount decimal(19,4), NetAmountRon decimal(19,4), VatRateId int, VatOperationType varchar(10),
        DeductiblePct decimal(5,2), VatAmount decimal(19,4), VatAmountRon decimal(19,4), ReceiptVatAmountRon decimal(19,4), CostCenterId int, ProjectId int,
        SourceDocumentType varchar(40), SourceDocumentId bigint, SourceLineId bigint, Notes nvarchar(500), AdvanceInvoiceId bigint, NonStockAssetKind tinyint,
        ReceiptNetAmountRon decimal(19,4));

    IF NOT EXISTS (SELECT 1 FROM #Lines)
        THROW 53016, N'Factura are cel puțin o linie.', 1;
    IF EXISTS (SELECT 1 FROM #Lines WHERE ItemVariantId IS NULL OR NOT EXISTS (SELECT 1 FROM core.ItemVariant AS v WHERE v.Id = #Lines.ItemVariantId))
        THROW 53404, N'Fiecare linie a facturii are o variantă de articol.', 1;
    -- Referintele sunt ale firmei curente (SP-25; R115).
    IF EXISTS (SELECT 1 FROM (VALUES (@CostCenterId, 'COST_CENTER'), (@ProjectId, 'PROJECT')) AS x (Id, DimensionType)
               WHERE x.Id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.DimensionValue AS d
                   WHERE d.Id = x.Id AND d.CompanyId = @CompanyId AND d.DimensionType = x.DimensionType))
       OR EXISTS (SELECT 1 FROM #Lines AS l
                  CROSS APPLY (VALUES (l.CostCenterId, 'COST_CENTER'), (l.ProjectId, 'PROJECT')) AS x (Id, DimensionType)
                  WHERE x.Id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.DimensionValue AS d
                      WHERE d.Id = x.Id AND d.CompanyId = @CompanyId AND d.DimensionType = x.DimensionType))
       OR EXISTS (SELECT 1 FROM OPENJSON(ISNULL(@Splits, N'[]')) WITH (CostCenterId int, ProjectId int) AS l
                  CROSS APPLY (VALUES (l.CostCenterId, 'COST_CENTER'), (l.ProjectId, 'PROJECT')) AS x (Id, DimensionType)
                  WHERE x.Id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.DimensionValue AS d
                      WHERE d.Id = x.Id AND d.CompanyId = @CompanyId AND d.DimensionType = x.DimensionType))
        THROW 53015, N'Un centru de cost sau un proiect al facturii nu există în firmă.', 1;
    IF EXISTS (SELECT 1 FROM #Lines WHERE LineKind NOT BETWEEN 1 AND 6 OR UomFactor <= 0 OR UnitPrice < 0 OR DiscountPct NOT BETWEEN 0 AND 100
               OR DeductiblePct NOT BETWEEN 0 AND 100 OR (Qty = 0 AND NetAmount = 0))
        THROW 53016, N'O linie a facturii are felul, prețul, reducerea sau procentul deductibil în afara limitelor.', 1;
    -- Linia de imobilizare (M2.4): doar pe liniile de serviciu/cheltuială ale unei facturi (nu pe avans); linia notei de credit poartă felul liniei de factură pe care o
    -- scade (R214), ca nota să scadă 231, nu cheltuiala.
    IF EXISTS (SELECT 1 FROM #Lines AS l
               WHERE l.NonStockAssetKind NOT IN (0, 1, 2)
                  OR (l.NonStockAssetKind > 0 AND (l.LineKind <> 2 OR @DocKind = 2
                      OR (@DocKind = 3 AND NOT EXISTS (SELECT 1 FROM purch.SupplierInvoiceLine AS s JOIN purch.SupplierInvoice AS i ON i.Id = s.InvoiceId
                                                       WHERE l.SourceDocumentType = 'Purchasing.SupplierInvoice' AND s.Id = l.SourceLineId AND i.CompanyId = @CompanyId
                                                         AND s.NonStockAssetKind = l.NonStockAssetKind)))))
        THROW 53016, N'Doar o linie de serviciu sau cheltuială a unei facturi poate fi imobilizare sau investiție în curs; nota de credit ia felul liniei pe care o scade.', 1;
    IF EXISTS (SELECT 1 FROM #Lines WHERE NonStockAssetKind = 2 AND ProjectId IS NULL) AND @ProjectId IS NULL
        THROW 53016, N'Linia de investiție în curs cere proiectul investiției (pe linie sau pe factură).', 1;
    IF EXISTS (SELECT 1 FROM #Lines AS l WHERE NOT EXISTS (SELECT 1 FROM core.VatRate AS r WHERE r.Id = l.VatRateId))
        THROW 53015, N'O linie are o cotă de TVA inexistentă.', 1;
    IF EXISTS (SELECT 1 FROM #Lines AS l WHERE l.AdvanceInvoiceId IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM purch.SupplierInvoice AS a WHERE a.Id = l.AdvanceInvoiceId AND a.CompanyId = @CompanyId AND a.DocKind = 2))
        THROW 53016, N'Linia de regularizare trimite la o factură de avans inexistentă.', 1;

    DECLARE @Status tinyint;
    IF @Id IS NOT NULL
    BEGIN
        SELECT @Status = [Status] FROM purch.SupplierInvoice WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 53017, N'Factura nu există.', 1;
        IF @Status <> 1
            THROW 53403, N'Doar o ciornă de factură se poate modifica.', 1;
        IF @RowVersion IS NULL OR NOT EXISTS (SELECT 1 FROM purch.SupplierInvoice WHERE Id = @Id AND RowVersion = @RowVersion)
            THROW 53014, N'Factura a fost modificată de alt utilizator; reîncărcați datele.', 1;
    END;

    IF @CreditReason IS NOT NULL AND (@DocKind <> 3 OR @CreditReason NOT IN (1, 2, 3))
        THROW 53423, N'Motivul se alege numai pe nota de credit: „facturat în plus”, „se refacturează” sau „reducere de preț”.', 1;

    -- Dublura (regula 2): verificata aici, cu mesaj, si garantata de indexul unic; randurile cu aceeasi cheie se blocheaza (RCSI, SP-14).
    DECLARE @Key nvarchar(40) = UPPER(REPLACE(REPLACE(REPLACE(REPLACE(@SupplierDocNo, N' ', N''), N'-', N''), N'/', N''), N'.', N''));
    IF EXISTS (SELECT 1 FROM purch.SupplierInvoice WITH (UPDLOCK, HOLDLOCK)
               WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND SupplierDocKey = @Key AND DocKind = @DocKind AND FiscalYear = YEAR(@DocumentDate)
                 AND [Status] NOT IN (4, 9) AND IsInternalReversal = 0 AND (@Id IS NULL OR Id <> @Id))
        THROW 53401, N'Factura furnizorului cu acest număr este deja înregistrată în anul ei.', 1;

    -- TVA-ul din antet e cel datorat furnizorului: handlerul lasa afara TVA-ul liniilor cu taxare inversa (A-AE), autolichidat (4426 = 4427).
    DECLARE @Total decimal(19,4) = @NetAmount + @VatAmount, @TotalRon decimal(19,4) = @NetAmountRon + @VatAmountRon;
    DECLARE @ReverseCharge bit = CASE WHEN EXISTS (SELECT 1 FROM #Lines WHERE VatOperationType IN ('A-AE', 'A-IC-B', 'A-IC-S')) THEN 1 ELSE 0 END;

    IF @Id IS NULL
    BEGIN
        INSERT INTO purch.SupplierInvoice (CompanyId, DocKind, TransactionTypeId, PartnerId, SupplierDocNo, DocumentDate, ReceivedDate, AccountingDate, CurrencyCode, ExchangeRate,
            ExchangeRateDate, IsVatOnCollection, IsReverseCharge, EInvoiceStatus, EInvoiceIndexNo, ReversedInvoiceId, NetAmount, VatAmount, TotalAmount, NetAmountRon,
            VatAmountRon, TotalAmountRon, SupplierTotalAmount, CostCenterId, ProjectId, WarehouseId, Notes, AdvanceOrderId, CreditReason, CreatedBy)
        VALUES (@CompanyId, @DocKind, @TransactionTypeId, @PartnerId, @SupplierDocNo, @DocumentDate, @ReceivedDate, @AccountingDate, @CurrencyCode, @ExchangeRate,
            @ExchangeRateDate, @IsVatOnCollection, @ReverseCharge, @EInvoiceStatus, NULLIF(LTRIM(RTRIM(@EInvoiceIndexNo)), N''), @ReversedInvoiceId, @NetAmount, @VatAmount,
            @Total, @NetAmountRon, @VatAmountRon, @TotalRon, @SupplierTotalAmount, @CostCenterId, @ProjectId, @WarehouseId, @Notes, @AdvanceOrderId, @CreditReason, @ActorId);
        SET @Id = SCOPE_IDENTITY();
        EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.SupplierInvoice', @DocumentId = @Id,
            @FromStatus = NULL, @ToStatus = 1, @Reason = NULL, @UserId = @ActorId;
    END
    ELSE
    BEGIN
        UPDATE purch.SupplierInvoice
        SET PartnerId = @PartnerId, SupplierDocNo = @SupplierDocNo, DocumentDate = @DocumentDate, ReceivedDate = @ReceivedDate, AccountingDate = @AccountingDate,
            CurrencyCode = @CurrencyCode, ExchangeRate = @ExchangeRate, ExchangeRateDate = @ExchangeRateDate, IsVatOnCollection = @IsVatOnCollection,
            IsReverseCharge = @ReverseCharge, EInvoiceStatus = @EInvoiceStatus, EInvoiceIndexNo = NULLIF(LTRIM(RTRIM(@EInvoiceIndexNo)), N''), NetAmount = @NetAmount,
            VatAmount = @VatAmount, TotalAmount = @Total, NetAmountRon = @NetAmountRon, VatAmountRon = @VatAmountRon, TotalAmountRon = @TotalRon,
            SupplierTotalAmount = @SupplierTotalAmount, CostCenterId = @CostCenterId, ProjectId = @ProjectId, WarehouseId = @WarehouseId, Notes = @Notes,
            CreditReason = @CreditReason, ApprovalStatus = 0, RequiredApprovalLevel = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        WHERE Id = @Id;
        DELETE s FROM purch.SupplierInvoiceLineSplit AS s JOIN purch.SupplierInvoiceLine AS l ON l.Id = s.LineId WHERE l.InvoiceId = @Id;
        DELETE m FROM purch.SupplierInvoiceMatch AS m JOIN purch.SupplierInvoiceLine AS l ON l.Id = m.LineId WHERE l.InvoiceId = @Id;
        DELETE FROM purch.SupplierInvoiceLine WHERE InvoiceId = @Id;
        DELETE FROM purch.SupplierInvoiceVat WHERE InvoiceId = @Id;
        DELETE FROM purch.SupplierInvoiceSchedule WHERE InvoiceId = @Id;
    END;

    INSERT INTO purch.SupplierInvoiceLine (InvoiceId, LineNumber, LineKind, ItemVariantId, UomId, UomFactor, Qty, QtyBase, UnitPrice, DiscountPct, NetAmount, NetAmountRon,
        VatRateId, VatOperationType, DeductiblePct, VatAmount, VatAmountRon, ReceiptVatAmountRon, CostCenterId, ProjectId, SourceDocumentType, SourceDocumentId, SourceLineId, Notes,
        AdvanceInvoiceId, NonStockAssetKind, ReceiptNetAmountRon)
    SELECT @Id, LineNumber, LineKind, ItemVariantId, UomId, UomFactor, Qty, QtyBase, UnitPrice, DiscountPct, NetAmount, NetAmountRon, VatRateId, VatOperationType, DeductiblePct,
           VatAmount, VatAmountRon, ReceiptVatAmountRon, CostCenterId, ProjectId, SourceDocumentType, SourceDocumentId, SourceLineId, Notes, AdvanceInvoiceId, NonStockAssetKind,
           ReceiptNetAmountRon
    FROM #Lines;

    INSERT INTO purch.SupplierInvoiceVat (InvoiceId, VatRateId, VatOperationType, BaseAmount, VatCalculated, VatDocument, VatAmount)
    SELECT @Id, VatRateId, VatOperationType, BaseAmount, VatCalculated, VatDocument, VatAmount
    FROM OPENJSON(@Vat) WITH (VatRateId int, VatOperationType varchar(10), BaseAmount decimal(19,4), VatCalculated decimal(19,4), VatDocument decimal(19,4),
        VatAmount decimal(19,4));

    INSERT INTO purch.SupplierInvoiceSchedule (InvoiceId, Seq, DueDate, Amount)
    SELECT @Id, Seq, DueDate, Amount FROM OPENJSON(@Schedule) WITH (Seq smallint, DueDate date, Amount decimal(19,4));

    INSERT INTO purch.SupplierInvoiceLineSplit (LineId, CostCenterId, ProjectId, Pct, Amount, AmountRon)
    SELECT l.Id, x.CostCenterId, x.ProjectId, x.Pct, x.Amount, x.AmountRon
    FROM OPENJSON(ISNULL(@Splits, N'[]')) WITH (LineNumber smallint, CostCenterId int, ProjectId int, Pct decimal(9,4), Amount decimal(19,4), AmountRon decimal(19,4)) AS x
    JOIN purch.SupplierInvoiceLine AS l ON l.InvoiceId = @Id AND l.LineNumber = x.LineNumber;

    SELECT Id, RowVersion FROM purch.SupplierInvoice WHERE Id = @Id;
    SELECT LineNumber, Id AS LineId FROM purch.SupplierInvoiceLine WHERE InvoiceId = @Id ORDER BY LineNumber;
END;
