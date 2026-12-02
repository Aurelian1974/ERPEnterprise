CREATE OR ALTER PROCEDURE purch.usp_SupplierReturn_Save
    @Id                bigint = NULL,
    @CompanyId         int,
    @TransactionTypeId int,
    @PartnerId         int,
    @DepotId           int = NULL,
    @WarehouseId       int,
    @ReturnDate        date,
    @CurrencyCode      char(3),
    @ExchangeRate      decimal(19,8),
    @ReasonId          int = NULL,
    @Reason            nvarchar(500) = NULL,
    @ExpectCreditNote  bit,
    @TransportUit      nvarchar(40) = NULL,
    @VehicleNo         nvarchar(20) = NULL,
    @DriverName        nvarchar(100) = NULL,
    @Notes             nvarchar(500) = NULL,
    @NetAmount         decimal(19,4),
    @NetAmountRon      decimal(19,4),
    @VatAmountRon      decimal(19,4),
    @CostAmountRon     decimal(19,4),
    @Lines             nvarchar(max),
    @RowVersion        binary(8) = NULL,
    @ActorId           int
AS
BEGIN
    -- Salveaza returul la furnizor in ciorna (02.04, A4 3.5, 4.11). @Lines = tablou JSON {LineNumber, ItemVariantId, UomId, UomFactor, Qty, QtyBase, LotId, LotCode, SerialId,
    -- SerialNo, SourceReceiptLineId, SourceTrackingId, UnitPrice, DiscountPct, VatRateId, NetAmount, NetAmountRon, VatAmountRon, UnitCostRon, CostAmountRon, CostCenterId,
    -- ProjectId}; valorile le calculeaza handlerul (SP-13), liniile se inlocuiesc integral. Linia din NIR: randul de urmarire e al liniei NIR-ului, NIR-ul e validat, nestornat, al
    -- aceluiasi furnizor si al aceleiasi gestiuni, lotul si seria sunt ale randului, iar cantitatea returnata din rand (ciorne si validate) nu depaseste randul: 53318.
    -- Fara motiv: 53320. Retur care nu e ciorna: 53016; lipsa: 53017; versiune diferita: 53014; furnizor, varianta sau cota inexistente: 53015; partener fara rol de
    -- furnizor: 53002. Intoarce Id-ul si versiunea, iar pe al doilea set liniile (LineNumber, Id).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SET @Reason = NULLIF(LTRIM(RTRIM(@Reason)), N'');
    SET @Notes = NULLIF(LTRIM(RTRIM(@Notes)), N'');
    SET @TransportUit = NULLIF(LTRIM(RTRIM(@TransportUit)), N'');
    IF @ReasonId IS NULL AND @Reason IS NULL
        THROW 53320, N'Returul la furnizor cere un motiv.', 1;
    IF @ExchangeRate IS NULL OR @ExchangeRate <= 0
        THROW 53016, N'Cursul returului nu este valid.', 1;

    DECLARE @IsSupplier bit = (SELECT IsSupplier FROM core.Partner WHERE Id = @PartnerId AND IsActive = 1);
    IF @IsSupplier IS NULL
        THROW 53015, N'Furnizorul nu există sau este inactiv.', 1;
    IF @IsSupplier = 0
        THROW 53002, N'Partenerul nu are rolul de furnizor.', 1;

    CREATE TABLE #Lines (
        LineNumber smallint NOT NULL PRIMARY KEY, ItemVariantId int NOT NULL, UomId int NOT NULL, UomFactor decimal(19,6) NOT NULL, Qty decimal(19,6) NOT NULL,
        QtyBase decimal(19,6) NOT NULL, LotId int NULL, LotCode nvarchar(60) NULL, SerialId int NULL, SerialNo nvarchar(100) NULL, SourceReceiptLineId bigint NULL,
        SourceTrackingId bigint NULL, UnitPrice decimal(19,6) NOT NULL, DiscountPct decimal(9,4) NOT NULL, VatRateId int NOT NULL, NetAmount decimal(19,4) NOT NULL,
        NetAmountRon decimal(19,4) NOT NULL, VatAmountRon decimal(19,4) NOT NULL, UnitCostRon decimal(19,6) NULL, CostAmountRon decimal(19,4) NULL, CostCenterId int NULL,
        ProjectId int NULL);
    INSERT INTO #Lines
    SELECT LineNumber, ItemVariantId, UomId, UomFactor, Qty, QtyBase, LotId, NULLIF(LotCode, N''), SerialId, NULLIF(SerialNo, N''), SourceReceiptLineId, SourceTrackingId,
           UnitPrice, ISNULL(DiscountPct, 0), VatRateId, NetAmount, NetAmountRon, VatAmountRon, UnitCostRon, CostAmountRon, CostCenterId, ProjectId
    FROM OPENJSON(@Lines) WITH (LineNumber smallint, ItemVariantId int, UomId int, UomFactor decimal(19,6), Qty decimal(19,6), QtyBase decimal(19,6), LotId int,
        LotCode nvarchar(60), SerialId int, SerialNo nvarchar(100), SourceReceiptLineId bigint, SourceTrackingId bigint, UnitPrice decimal(19,6), DiscountPct decimal(9,4),
        VatRateId int, NetAmount decimal(19,4), NetAmountRon decimal(19,4), VatAmountRon decimal(19,4), UnitCostRon decimal(19,6), CostAmountRon decimal(19,4),
        CostCenterId int, ProjectId int);

    IF NOT EXISTS (SELECT 1 FROM #Lines) OR EXISTS (SELECT 1 FROM #Lines WHERE Qty <= 0 OR QtyBase <= 0 OR UomFactor <= 0 OR UnitPrice < 0)
        THROW 53016, N'Returul are cel puțin o linie, cu cantitate pozitivă și preț nenegativ.', 1;

    IF EXISTS (SELECT 1 FROM #Lines AS l WHERE NOT EXISTS (SELECT 1 FROM core.ItemVariant AS v WHERE v.Id = l.ItemVariantId))
       OR EXISTS (SELECT 1 FROM #Lines AS l WHERE NOT EXISTS (SELECT 1 FROM core.VatRate AS r WHERE r.Id = l.VatRateId))
        THROW 53015, N'O linie are o variantă sau o cotă de TVA inexistentă.', 1;

    -- Liniile din NIR: randul de urmarire si linia lui, NIR-ul validat al aceluiasi furnizor si al aceleiasi gestiuni, linia nestornata; lotul si seria sunt ale randului.
    IF EXISTS (
        SELECT 1 FROM #Lines AS l
        WHERE l.SourceReceiptLineId IS NOT NULL AND NOT EXISTS (
            SELECT 1
            FROM purch.GoodsReceiptLine AS rl
            JOIN purch.GoodsReceipt AS r ON r.Id = rl.ReceiptId
            LEFT JOIN purch.GoodsReceiptLineTracking AS t ON t.Id = l.SourceTrackingId
            WHERE rl.Id = l.SourceReceiptLineId AND r.CompanyId = @CompanyId AND r.[Status] = 3 AND r.IsReversal = 0 AND r.PartnerId = @PartnerId
              AND r.WarehouseId = @WarehouseId AND rl.ItemVariantId = l.ItemVariantId
              AND (l.SourceTrackingId IS NULL OR (t.LineId = rl.Id AND ISNULL(t.LotId, 0) = ISNULL(l.LotId, 0) AND ISNULL(t.SerialId, 0) = ISNULL(l.SerialId, 0)))
              AND NOT EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS x WHERE x.ReversalOfLineId = rl.Id)))
        THROW 53318, N'Lotul sau seria returnată nu provine din NIR-ul sursă (alt furnizor, altă gestiune, NIR nevalidat sau stornat).', 1;

    DECLARE @Status tinyint;
    IF @Id IS NOT NULL
    BEGIN
        SELECT @Status = [Status] FROM purch.SupplierReturn WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 53017, N'Returul nu există.', 1;
        IF @Status <> 1
            THROW 53016, N'Doar o ciornă de retur se poate modifica.', 1;
        IF @RowVersion IS NULL OR NOT EXISTS (SELECT 1 FROM purch.SupplierReturn WHERE Id = @Id AND RowVersion = @RowVersion)
            THROW 53014, N'Returul a fost modificat de alt utilizator; reîncărcați datele.', 1;
    END;

    -- Cantitatea returnata dintr-un rand de urmarire (ciornele si retururile validate, fara acest retur) plus cea de acum nu depaseste randul; randurile se blocheaza,
    -- ca doua retururi simultane din acelasi lot sa nu treaca amandoua de verificare (RCSI, SP-14).
    IF EXISTS (
        SELECT 1
        FROM (SELECT SourceTrackingId, SUM(QtyBase) AS QtyBase FROM #Lines WHERE SourceTrackingId IS NOT NULL GROUP BY SourceTrackingId) AS n
        JOIN purch.GoodsReceiptLineTracking AS t WITH (UPDLOCK, HOLDLOCK) ON t.Id = n.SourceTrackingId
        WHERE n.QtyBase + ISNULL((SELECT SUM(x.QtyBase) FROM purch.SupplierReturnLine AS x JOIN purch.SupplierReturn AS sr ON sr.Id = x.ReturnId
                                  WHERE x.SourceTrackingId = t.Id AND sr.[Status] IN (1, 3) AND (@Id IS NULL OR sr.Id <> @Id)), 0) > t.QtyBase)
        THROW 53318, N'Cantitatea returnată depășește cantitatea lotului din NIR-ul sursă.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO purch.SupplierReturn (CompanyId, TransactionTypeId, PartnerId, DepotId, WarehouseId, ReturnDate, CurrencyCode, ExchangeRate, ReasonId, Reason,
            ExpectCreditNote, TransportUit, VehicleNo, DriverName, NetAmount, NetAmountRon, VatAmountRon, CostAmountRon, Notes, CreatedBy)
        VALUES (@CompanyId, @TransactionTypeId, @PartnerId, @DepotId, @WarehouseId, @ReturnDate, @CurrencyCode, @ExchangeRate, @ReasonId, @Reason, @ExpectCreditNote,
            @TransportUit, @VehicleNo, @DriverName, @NetAmount, @NetAmountRon, @VatAmountRon, @CostAmountRon, @Notes, @ActorId);
        SET @Id = SCOPE_IDENTITY();
        EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.SupplierReturn', @DocumentId = @Id,
            @FromStatus = NULL, @ToStatus = 1, @Reason = NULL, @UserId = @ActorId;
    END
    ELSE
    BEGIN
        UPDATE purch.SupplierReturn
        SET PartnerId = @PartnerId, DepotId = @DepotId, WarehouseId = @WarehouseId, ReturnDate = @ReturnDate, CurrencyCode = @CurrencyCode, ExchangeRate = @ExchangeRate,
            ReasonId = @ReasonId, Reason = @Reason, ExpectCreditNote = @ExpectCreditNote, TransportUit = @TransportUit, VehicleNo = @VehicleNo, DriverName = @DriverName,
            NetAmount = @NetAmount, NetAmountRon = @NetAmountRon, VatAmountRon = @VatAmountRon, CostAmountRon = @CostAmountRon, Notes = @Notes,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        WHERE Id = @Id;
        DELETE FROM purch.SupplierReturnLine WHERE ReturnId = @Id;
    END;

    INSERT INTO purch.SupplierReturnLine (ReturnId, LineNumber, ItemVariantId, UomId, UomFactor, Qty, QtyBase, LotId, LotCode, SerialId, SerialNo, SourceReceiptLineId,
        SourceTrackingId, UnitPrice, DiscountPct, VatRateId, NetAmount, NetAmountRon, VatAmountRon, UnitCostRon, CostAmountRon, CostCenterId, ProjectId)
    SELECT @Id, LineNumber, ItemVariantId, UomId, UomFactor, Qty, QtyBase, LotId, LotCode, SerialId, SerialNo, SourceReceiptLineId, SourceTrackingId, UnitPrice, DiscountPct,
           VatRateId, NetAmount, NetAmountRon, VatAmountRon, UnitCostRon, CostAmountRon, CostCenterId, ProjectId
    FROM #Lines;

    SELECT Id, RowVersion FROM purch.SupplierReturn WHERE Id = @Id;
    SELECT LineNumber, Id AS LineId FROM purch.SupplierReturnLine WHERE ReturnId = @Id ORDER BY LineNumber;
END;
