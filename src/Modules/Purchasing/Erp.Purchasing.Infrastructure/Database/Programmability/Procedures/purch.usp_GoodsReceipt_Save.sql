CREATE OR ALTER PROCEDURE purch.usp_GoodsReceipt_Save
    @Id                bigint = NULL,
    @CompanyId         int,
    @TransactionTypeId int = NULL,
    @PartnerId         int,
    @DepotId           int = NULL,
    @WarehouseId       int,
    @ReceiptDate       date,
    @CurrencyCode      char(3),
    @ExchangeRate      decimal(19,8),
    @ExchangeRateDate  date = NULL,
    @SupplierDocKind   tinyint,
    @SupplierDocNo     nvarchar(40) = NULL,
    @SupplierDocDate   date = NULL,
    @Notes             nvarchar(500) = NULL,
    @NetAmount         decimal(19,4),
    @NetAmountRon      decimal(19,4),
    @VatAmountRon      decimal(19,4),
    @Lines             nvarchar(max),
    @RowVersion        binary(8) = NULL,
    @ActorId           int,
    @IsBlind           bit = 0
AS
BEGIN
    -- Salveaza NIR-ul in ciorna (02.04, A4 3.2–3.3, 4.2), cu liniile si randurile de urmarire. @Lines = tablou JSON {Id, LineNumber, ItemVariantId, UomId, UomFactor,
    -- DocQty, ExpectedQty, CountedQty, AcceptedQty, RefusedQty, UnitPrice, DiscountPct, VatRateId, NetAmount, NetAmountRon, VatAmountRon, UnitCostRon, CostCenterId,
    -- ProjectId, CloseSourceRemainder, OverToleranceReason, Notes, Tracking: [{Seq, Qty, QtyBase, LotCode, ProductionDate, ExpiryDate, SerialNo, Gs1Raw}]}; valorile
    -- le calculeaza handlerul (SP-13). La NIR-ul generat din surse liniile se potrivesc dupa Id si nu se adauga, nu se sterg si nu-si schimba varianta si UM (Nucleu 3.6.4);
    -- la NIR-ul manual se inlocuiesc. O linie cu cantitate acceptata si fara randuri de urmarire primeste unul singur, fara lot. Randurile de urmarire se inlocuiesc integral.
    -- NIR validat, stornat sau anulat: 53301; furnizor, varianta, moneda sau dimensiune inexistente: 53015; partener fara rol de furnizor: 53002; UM in afara setului: 53005;
    -- NIR nou fara document sursa, de la un furnizor blocat in firma: 53010 (R154; blocarea de pe fisa partenerului o verifica handlerul); tranzactie lipsa: 53009; date nevalide: 53016; NIR lipsa: 53017; versiune diferita: 53014. Gestiunea (53302) o verifica handlerul prin Stocuri.
    -- GoodsReceipt.Status: 1 ciorna, 2 in numarare. TransactionType.Mode: 1 manuala, 2 din surse. SupplierDocKind: 1 aviz, 2 factura, 3 fara document.
    -- GoodsReceiptLine.NonStockAssetKind: 0 linie obisnuita, 1 mijloc fix receptionat (articol nestocabil).
    -- Intoarce Id-ul si versiunea, iar pe al doilea set liniile (LineNumber, Id).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SET @SupplierDocNo = NULLIF(LTRIM(RTRIM(@SupplierDocNo)), N'');
    SET @Notes = NULLIF(LTRIM(RTRIM(@Notes)), N'');
    IF @SupplierDocKind NOT IN (1, 2, 3) OR @ExchangeRate <= 0
        THROW 53016, N'Tipul documentului furnizorului sau cursul NIR-ului nu sunt valide.', 1;

    DECLARE @IsSupplier bit = (SELECT IsSupplier FROM core.Partner WHERE Id = @PartnerId AND IsActive = 1);
    IF @IsSupplier IS NULL
        THROW 53015, N'Furnizorul nu există sau este inactiv.', 1;
    IF @IsSupplier = 0
        THROW 53002, N'Partenerul nu are rolul de furnizor.', 1;
    IF NOT EXISTS (SELECT 1 FROM core.Currency WHERE Code = @CurrencyCode AND IsActive = 1)
        THROW 53015, N'Moneda nu există sau este inactivă.', 1;

    CREATE TABLE #Lines (
        Id bigint NULL, LineNumber smallint NOT NULL PRIMARY KEY, ItemVariantId int NULL, UomId int NULL, UomFactor decimal(19,6) NULL, DocQty decimal(19,6) NULL,
        ExpectedQty decimal(19,6) NULL, CountedQty decimal(19,6) NULL, AcceptedQty decimal(19,6) NULL, RefusedQty decimal(19,6) NULL, UnitPrice decimal(19,6) NULL,
        DiscountPct decimal(9,4) NOT NULL, VatRateId int NULL, NetAmount decimal(19,4) NULL, NetAmountRon decimal(19,4) NULL, VatAmountRon decimal(19,4) NULL,
        UnitCostRon decimal(19,6) NULL, CostCenterId int NULL, ProjectId int NULL, CloseSourceRemainder bit NOT NULL, OverToleranceReason nvarchar(500) NULL,
        Notes nvarchar(500) NULL, Tracking nvarchar(max) NULL, NonStockAssetKind tinyint NOT NULL);
    INSERT INTO #Lines
    SELECT Id, LineNumber, ItemVariantId, UomId, UomFactor, DocQty, ExpectedQty, CountedQty, AcceptedQty, RefusedQty, UnitPrice, ISNULL(DiscountPct, 0), VatRateId, NetAmount,
           NetAmountRon, VatAmountRon, UnitCostRon, CostCenterId, ProjectId, ISNULL(CloseSourceRemainder, 0), NULLIF(LTRIM(RTRIM(OverToleranceReason)), N''),
           NULLIF(LTRIM(RTRIM(Notes)), N''), Tracking, ISNULL(NonStockAssetKind, 0)
    FROM OPENJSON(ISNULL(@Lines, N'[]')) WITH (
        Id bigint '$.Id', LineNumber smallint '$.LineNumber', ItemVariantId int '$.ItemVariantId', UomId int '$.UomId', UomFactor decimal(19,6) '$.UomFactor',
        DocQty decimal(19,6) '$.DocQty', ExpectedQty decimal(19,6) '$.ExpectedQty', CountedQty decimal(19,6) '$.CountedQty', AcceptedQty decimal(19,6) '$.AcceptedQty',
        RefusedQty decimal(19,6) '$.RefusedQty', UnitPrice decimal(19,6) '$.UnitPrice', DiscountPct decimal(9,4) '$.DiscountPct', VatRateId int '$.VatRateId',
        NetAmount decimal(19,4) '$.NetAmount', NetAmountRon decimal(19,4) '$.NetAmountRon', VatAmountRon decimal(19,4) '$.VatAmountRon', UnitCostRon decimal(19,6) '$.UnitCostRon',
        CostCenterId int '$.CostCenterId', ProjectId int '$.ProjectId', CloseSourceRemainder bit '$.CloseSourceRemainder', OverToleranceReason nvarchar(500) '$.OverToleranceReason',
        Notes nvarchar(500) '$.Notes', Tracking nvarchar(max) '$.Tracking' AS JSON, NonStockAssetKind tinyint '$.NonStockAssetKind');

    IF NOT EXISTS (SELECT 1 FROM #Lines)
        THROW 53016, N'NIR-ul trebuie să aibă cel puțin o linie.', 1;
    IF EXISTS (SELECT 1 FROM #Lines WHERE ItemVariantId IS NULL OR UomId IS NULL OR UomFactor IS NULL OR UomFactor <= 0 OR CountedQty IS NULL OR AcceptedQty IS NULL
                                       OR RefusedQty IS NULL OR CountedQty < 0 OR AcceptedQty < 0 OR RefusedQty < 0 OR AcceptedQty + RefusedQty <> CountedQty
                                       OR UnitPrice IS NULL OR UnitPrice < 0 OR DiscountPct NOT BETWEEN 0 AND 100 OR VatRateId IS NULL OR NetAmount IS NULL
                                       OR NetAmountRon IS NULL OR VatAmountRon IS NULL OR UnitCostRon IS NULL OR UnitCostRon < 0)
        THROW 53016, N'O linie are cantități (numărată = acceptată + refuzată), preț, reducere, cotă de TVA sau valori nevalide.', 1;
    IF EXISTS (SELECT 1 FROM #Lines AS l WHERE NOT EXISTS (SELECT 1 FROM core.ItemVariant AS v WHERE v.Id = l.ItemVariantId AND v.IsActive = 1))
        THROW 53015, N'O linie are o variantă de articol inexistentă sau inactivă.', 1;
    -- Linia de imobilizare (02.15 M2.4b): doar mijloc fix (1), pe un articol nestocabil (bunul nu intra in stoc, ci pe 231.PRL).
    IF EXISTS (SELECT 1 FROM #Lines AS l JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId JOIN core.Item AS it ON it.Id = v.ItemId
               WHERE l.NonStockAssetKind NOT IN (0, 1) OR (l.NonStockAssetKind = 1 AND it.IsStockable = 1))
        THROW 53016, N'Doar o linie cu un articol nestocabil poate fi mijloc fix recepționat.', 1;
    IF EXISTS (SELECT 1 FROM #Lines AS l
               WHERE NOT EXISTS (SELECT 1 FROM core.ItemVariant AS v JOIN core.v_ItemUom AS iu ON iu.ItemId = v.ItemId WHERE v.Id = l.ItemVariantId AND iu.UomId = l.UomId))
        THROW 53005, N'O linie are o unitate de măsură care nu face parte din setul articolului.', 1;
    IF EXISTS (SELECT 1 FROM #Lines AS l WHERE l.CostCenterId IS NOT NULL AND NOT EXISTS
                  (SELECT 1 FROM core.DimensionValue AS d WHERE d.Id = l.CostCenterId AND d.CompanyId = @CompanyId AND d.DimensionType = 'COST_CENTER' AND d.IsActive = 1))
       OR EXISTS (SELECT 1 FROM #Lines AS l WHERE l.ProjectId IS NOT NULL AND NOT EXISTS
                  (SELECT 1 FROM core.DimensionValue AS d WHERE d.Id = l.ProjectId AND d.CompanyId = @CompanyId AND d.DimensionType = 'PROJECT' AND d.IsActive = 1))
        THROW 53015, N'Un centru de cost sau un proiect al unei linii nu există în firmă.', 1;

    DECLARE @Mode tinyint, @NewStatus tinyint = IIF(@IsBlind = 1, 2, 1);
    IF @Id IS NULL
    BEGIN
        IF @TransactionTypeId IS NULL
            SELECT TOP (1) @TransactionTypeId = Id FROM core.TransactionType
            WHERE Behavior = 'GoodsReceipt.Manual' AND DocumentType = 'Purchasing.GoodsReceipt' AND IsActive = 1 AND (CompanyId IS NULL OR CompanyId = @CompanyId)
            ORDER BY CASE WHEN CompanyId IS NULL THEN 1 ELSE 0 END, SortOrder, Id;
        SELECT @Mode = Mode FROM core.TransactionType
        WHERE Id = @TransactionTypeId AND IsActive = 1 AND DocumentType = 'Purchasing.GoodsReceipt' AND (CompanyId IS NULL OR CompanyId = @CompanyId);
        IF @Mode IS NULL
            THROW 53009, N'Nu există o tranzacție activă pentru NIR.', 1;
        IF @Mode = 1 AND EXISTS (SELECT 1 FROM purch.SupplierTerms WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND IsBlocked = 1)
            THROW 53010, N'Furnizorul este blocat în firmă; NIR-ul fără comandă sau aviz nu se înregistrează.', 1;

        INSERT INTO purch.GoodsReceipt (CompanyId, TransactionTypeId, PartnerId, DepotId, WarehouseId, ReceiptDate, AccountingDate, CurrencyCode, ExchangeRate, ExchangeRateDate,
            SupplierDocKind, SupplierDocNo, SupplierDocDate, [Status], IsBlind, NetAmount, NetAmountRon, VatAmountRon, Notes, CreatedBy)
        VALUES (@CompanyId, @TransactionTypeId, @PartnerId, @DepotId, @WarehouseId, @ReceiptDate, @ReceiptDate, @CurrencyCode, @ExchangeRate, @ExchangeRateDate,
            @SupplierDocKind, @SupplierDocNo, @SupplierDocDate, IIF(@IsBlind = 1, 2, 1), @IsBlind, @NetAmount, @NetAmountRon, @VatAmountRon, @Notes, @ActorId);
        SET @Id = SCOPE_IDENTITY();
        EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.GoodsReceipt', @DocumentId = @Id,
            @FromStatus = NULL, @ToStatus = @NewStatus, @Reason = NULL, @UserId = @ActorId;
    END
    ELSE
    BEGIN
        DECLARE @Status tinyint, @OldPartner int;
        SELECT @Status = r.[Status], @OldPartner = r.PartnerId, @Mode = t.Mode
        FROM purch.GoodsReceipt AS r WITH (UPDLOCK, HOLDLOCK) JOIN core.TransactionType AS t ON t.Id = r.TransactionTypeId
        WHERE r.Id = @Id AND r.CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 53017, N'NIR-ul nu există.', 1;
        IF @Status NOT IN (1, 2)
            THROW 53301, N'NIR-ul nu se mai poate modifica în starea lui actuală.', 1;
        IF @RowVersion IS NOT NULL AND NOT EXISTS (SELECT 1 FROM purch.GoodsReceipt WHERE Id = @Id AND RowVersion = @RowVersion)
            THROW 53014, N'NIR-ul a fost modificat între timp; reîncărcați-l.', 1;
        IF @PartnerId <> @OldPartner
            THROW 53016, N'Furnizorul unui NIR nu se schimbă.', 1;

        UPDATE purch.GoodsReceipt
        SET DepotId = @DepotId, WarehouseId = @WarehouseId, ReceiptDate = @ReceiptDate, AccountingDate = @ReceiptDate, CurrencyCode = @CurrencyCode, ExchangeRate = @ExchangeRate,
            ExchangeRateDate = @ExchangeRateDate, SupplierDocKind = @SupplierDocKind, SupplierDocNo = @SupplierDocNo, SupplierDocDate = @SupplierDocDate, NetAmount = @NetAmount,
            NetAmountRon = @NetAmountRon, VatAmountRon = @VatAmountRon, Notes = @Notes, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        WHERE Id = @Id;

        -- Liniile preluate din surse raman aceleasi (Nucleu 3.6.4): se potrivesc dupa Id, cu aceeasi varianta si UM, fara adaugari si stergeri.
        IF @Mode = 2
        BEGIN
            IF EXISTS (SELECT 1 FROM #Lines WHERE Id IS NULL)
               OR EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS g WHERE g.ReceiptId = @Id AND NOT EXISTS (SELECT 1 FROM #Lines AS l WHERE l.Id = g.Id))
               OR EXISTS (SELECT 1 FROM #Lines AS l JOIN purch.GoodsReceiptLine AS g ON g.Id = l.Id AND g.ReceiptId = @Id
                          WHERE g.ItemVariantId <> l.ItemVariantId OR g.UomId <> l.UomId)
                THROW 53016, N'Liniile unui NIR generat din surse nu se adaugă, nu se șterg și nu-și schimbă varianta sau unitatea de măsură.', 1;
        END;
        IF EXISTS (SELECT 1 FROM #Lines AS l WHERE l.Id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS g WHERE g.Id = l.Id AND g.ReceiptId = @Id))
            THROW 53016, N'O linie nu aparține acestui NIR.', 1;

        DELETE t FROM purch.GoodsReceiptLineTracking AS t JOIN purch.GoodsReceiptLine AS g ON g.Id = t.LineId WHERE g.ReceiptId = @Id;
        DELETE FROM purch.GoodsReceiptLine WHERE ReceiptId = @Id AND Id NOT IN (SELECT Id FROM #Lines WHERE Id IS NOT NULL);

        -- Numerele de linie se muta intai pe valori negative, ca reordonarea sa nu loveasca UQ (ReceiptId, LineNumber).
        UPDATE purch.GoodsReceiptLine SET LineNumber = -LineNumber WHERE ReceiptId = @Id;
        UPDATE g
        SET LineNumber = l.LineNumber, UomFactor = l.UomFactor, DocQty = l.DocQty, ExpectedQty = l.ExpectedQty, CountedQty = l.CountedQty, AcceptedQty = l.AcceptedQty,
            RefusedQty = l.RefusedQty, UnitPrice = l.UnitPrice, DiscountPct = l.DiscountPct, VatRateId = l.VatRateId, NetAmount = l.NetAmount, NetAmountRon = l.NetAmountRon,
            VatAmountRon = l.VatAmountRon, UnitCostRon = l.UnitCostRon, CostCenterId = l.CostCenterId, ProjectId = l.ProjectId, CloseSourceRemainder = l.CloseSourceRemainder,
            OverToleranceReason = l.OverToleranceReason, Notes = l.Notes, NonStockAssetKind = l.NonStockAssetKind
        FROM purch.GoodsReceiptLine AS g JOIN #Lines AS l ON l.Id = g.Id
        WHERE g.ReceiptId = @Id;
    END;

    INSERT INTO purch.GoodsReceiptLine (ReceiptId, LineNumber, ItemVariantId, UomId, UomFactor, DocQty, ExpectedQty, CountedQty, AcceptedQty, RefusedQty, UnitPrice, DiscountPct,
        VatRateId, NetAmount, NetAmountRon, VatAmountRon, UnitCostRon, CostCenterId, ProjectId, CloseSourceRemainder, OverToleranceReason, Notes, NonStockAssetKind)
    SELECT @Id, LineNumber, ItemVariantId, UomId, UomFactor, DocQty, ExpectedQty, CountedQty, AcceptedQty, RefusedQty, UnitPrice, DiscountPct, VatRateId, NetAmount, NetAmountRon,
           VatAmountRon, UnitCostRon, CostCenterId, ProjectId, CloseSourceRemainder, OverToleranceReason, Notes, NonStockAssetKind
    FROM #Lines WHERE Id IS NULL;

    -- Randurile de urmarire: cele din cerere, iar liniile cu cantitate acceptata si fara randuri primesc unul fara lot.
    INSERT INTO purch.GoodsReceiptLineTracking (LineId, Seq, Qty, QtyBase, LotCode, ProductionDate, ExpiryDate, SerialNo, Gs1Raw)
    SELECT g.Id, ISNULL(t.Seq, ROW_NUMBER() OVER (PARTITION BY g.Id ORDER BY (SELECT 1))), t.Qty, CAST(t.Qty * l.UomFactor AS decimal(19,6)),
           NULLIF(LTRIM(RTRIM(t.LotCode)), N''), t.ProductionDate, t.ExpiryDate, NULLIF(LTRIM(RTRIM(t.SerialNo)), N''), NULLIF(LTRIM(RTRIM(t.Gs1Raw)), N'')
    FROM #Lines AS l
    JOIN purch.GoodsReceiptLine AS g ON g.ReceiptId = @Id AND g.LineNumber = l.LineNumber
    CROSS APPLY OPENJSON(l.Tracking) WITH (Seq smallint '$.Seq', Qty decimal(19,6) '$.Qty', LotCode nvarchar(60) '$.LotCode', ProductionDate date '$.ProductionDate',
        ExpiryDate date '$.ExpiryDate', SerialNo nvarchar(100) '$.SerialNo', Gs1Raw nvarchar(200) '$.Gs1Raw') AS t
    WHERE g.AcceptedQty > 0 AND t.Qty > 0;

    -- Fiecare lot se rotunjeste separat, deci suma lor poate diferi la a sasea zecimala de cantitatea de baza a liniei; diferenta se pune pe ultimul lot (hotarat de
    -- Aurelian, 16.12.2026, R105), ca linia, stocul si returul sa aiba aceeasi cantitate. Numai cand loturile acopera toata cantitatea acceptata; altfel lipsa ramane
    -- vizibila si o refuza validarea.
    UPDATE t
    SET QtyBase = t.QtyBase + s.Diff
    FROM purch.GoodsReceiptLine AS g
    CROSS APPLY (SELECT g.AcceptedQtyBase - SUM(x.QtyBase) AS Diff, SUM(x.Qty) AS Qty, MAX(x.Seq) AS LastSeq
                 FROM purch.GoodsReceiptLineTracking AS x WHERE x.LineId = g.Id) AS s
    JOIN purch.GoodsReceiptLineTracking AS t ON t.LineId = g.Id AND t.Seq = s.LastSeq
    WHERE g.ReceiptId = @Id AND s.Qty = g.AcceptedQty AND s.Diff <> 0 AND t.QtyBase + s.Diff > 0;

    INSERT INTO purch.GoodsReceiptLineTracking (LineId, Seq, Qty, QtyBase)
    SELECT g.Id, 1, g.AcceptedQty, g.AcceptedQtyBase
    FROM purch.GoodsReceiptLine AS g
    WHERE g.ReceiptId = @Id AND g.AcceptedQty > 0 AND NOT EXISTS (SELECT 1 FROM purch.GoodsReceiptLineTracking AS t WHERE t.LineId = g.Id);

    SELECT Id, RowVersion FROM purch.GoodsReceipt WHERE Id = @Id;
    SELECT LineNumber, Id AS LineId FROM purch.GoodsReceiptLine WHERE ReceiptId = @Id ORDER BY LineNumber;
END;
