CREATE OR ALTER PROCEDURE purch.usp_GoodsReceipt_Reverse
    @CompanyId    int,
    @Id           bigint,
    @AllLines     bit,
    @LineIds      core.BigIdList READONLY,
    @Number       nvarchar(30),
    @ReversalDate date,
    @Today        date,
    @Reason       nvarchar(500) = NULL,
    @ActorId      int
AS
BEGIN
    -- Stornarea NIR-ului (02.04, A4 4.10): creeaza NIR-ul de stornare (numar nou, IsReversal = 1, aceleasi linii si randuri de urmarire, cantitati pozitive) pentru toate
    -- liniile cu cantitate acceptata nestornata (@AllLines = 1; lista se ignora) sau doar pentru cele alese (@AllLines = 0, liniile din @LineIds, core.BigIdList). Stocul, legaturile si evenimentul sunt ale handlerului,
    -- in aceeasi tranzactie (NET-07). Originalul trece in „Stornat” cand nu mai are nicio linie nestornata; altfel ramane „Validat”.
    -- NIR lipsa: 53017; nu e validat, e el insusi de stornare sau o linie aleasa nu poate fi stornata: 53301; data in viitor: 53315; factura legata: 53310; retur legat: 53311.
    -- Cifrele (SP-29): GoodsReceipt.Status 3 Validat, 4 Stornat; core.DocumentLink.State: 1 legatura in ciorna, 2 activa (0 inactiva).
    -- Intoarce seturile: (Id nou, versiunea, originalul complet stornat), (linie veche, linie noua), (rand de urmarire vechi, nou, miscarea de stoc veche).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @IsReversal bit;
    SELECT @Status = [Status], @IsReversal = IsReversal
    FROM purch.GoodsReceipt WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 53017, N'NIR-ul nu există.', 1;
    IF @Status <> 3 OR @IsReversal = 1
        THROW 53301, N'Se stornează doar un NIR validat, care nu e el însuși de stornare.', 1;
    IF @ReversalDate > @Today
        THROW 53315, N'Data stornării nu poate fi în viitor.', 1;

    DECLARE @Pick TABLE (LineId bigint NOT NULL PRIMARY KEY);
    INSERT INTO @Pick (LineId)
    SELECT l.Id FROM purch.GoodsReceiptLine AS l
    WHERE l.ReceiptId = @Id AND l.AcceptedQty > 0
      AND NOT EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS r WHERE r.ReversalOfLineId = l.Id)
      AND (@AllLines = 1 OR l.Id IN (SELECT i.Id FROM @LineIds AS i));
    IF NOT EXISTS (SELECT 1 FROM @Pick)
        THROW 53301, N'NIR-ul nu are linii de stornat: toate sunt deja stornate sau fără cantitate acceptată.', 1;
    IF ISNULL(@AllLines, 0) = 0 AND (SELECT COUNT(*) FROM @Pick) <> (SELECT COUNT(*) FROM @LineIds)
        THROW 53301, N'O linie aleasă nu aparține NIR-ului, nu are cantitate acceptată sau e deja stornată.', 1;

    IF EXISTS (SELECT 1 FROM core.DocumentLink AS d JOIN @Pick AS p ON p.LineId = d.SourceLineId
               WHERE d.SourceDocumentType = 'Purchasing.GoodsReceipt' AND d.SourceDocumentId = @Id AND d.ConsumptionGroup IN ('INVOICE', 'LANDED') AND d.State IN (1, 2))
        THROW 53310, N'NIR-ul (sau o linie aleasă) are factură sau costuri de achiziție legate; stornarea nu mai e posibilă, se face retur la furnizor.', 1;
    IF EXISTS (SELECT 1 FROM core.DocumentLink AS d JOIN @Pick AS p ON p.LineId = d.SourceLineId
               WHERE d.SourceDocumentType = 'Purchasing.GoodsReceipt' AND d.SourceDocumentId = @Id AND d.ConsumptionGroup = 'RETURN' AND d.State IN (1, 2))
        THROW 53311, N'NIR-ul (sau o linie aleasă) are retur legat; stornarea nu mai e posibilă.', 1;

    DECLARE @NewId bigint;
    INSERT INTO purch.GoodsReceipt (CompanyId, Number, TransactionTypeId, PartnerId, DepotId, WarehouseId, ReceiptDate, AccountingDate, CurrencyCode, ExchangeRate, ExchangeRateDate,
        SupplierDocKind, SupplierDocNo, SupplierDocDate, [Status], IsReversal, ReversalOfId, ReversalReason, NetAmount, NetAmountRon, VatAmountRon, ValidatedAt, ValidatedBy, Notes,
        CreatedBy, IsBlind)
    SELECT r.CompanyId, @Number, r.TransactionTypeId, r.PartnerId, r.DepotId, r.WarehouseId, @ReversalDate, @ReversalDate, r.CurrencyCode, r.ExchangeRate, r.ExchangeRateDate,
           r.SupplierDocKind, r.SupplierDocNo, r.SupplierDocDate, 3, 1, r.Id, @Reason,
           x.NetAmount, x.NetAmountRon, x.VatAmountRon, SYSUTCDATETIME(), @ActorId, @Reason, @ActorId, 0
    FROM purch.GoodsReceipt AS r
    CROSS APPLY (SELECT SUM(l.NetAmount) AS NetAmount, SUM(l.NetAmountRon) AS NetAmountRon, SUM(l.VatAmountRon) AS VatAmountRon
                 FROM purch.GoodsReceiptLine AS l JOIN @Pick AS p ON p.LineId = l.Id) AS x
    WHERE r.Id = @Id;
    SET @NewId = SCOPE_IDENTITY();

    INSERT INTO purch.GoodsReceiptLine (ReceiptId, LineNumber, ItemVariantId, UomId, UomFactor, DocQty, ExpectedQty, CountedQty, AcceptedQty, RefusedQty, UnitPrice, DiscountPct,
        VatRateId, NetAmount, NetAmountRon, VatAmountRon, UnitCostRon, CostCenterId, ProjectId, CloseSourceRemainder, OverToleranceReason, Notes, ReversalOfLineId,
        NonStockAssetKind)
    SELECT @NewId, CAST(ROW_NUMBER() OVER (ORDER BY l.LineNumber) AS smallint), l.ItemVariantId, l.UomId, l.UomFactor, NULL, NULL, l.AcceptedQty, l.AcceptedQty, 0, l.UnitPrice,
           l.DiscountPct, l.VatRateId, l.NetAmount, l.NetAmountRon, l.VatAmountRon, l.UnitCostRon, l.CostCenterId, l.ProjectId, 0, NULL, l.Notes, l.Id,
           l.NonStockAssetKind
    FROM purch.GoodsReceiptLine AS l JOIN @Pick AS p ON p.LineId = l.Id;

    INSERT INTO purch.GoodsReceiptLineTracking (LineId, Seq, Qty, QtyBase, LotCode, ProductionDate, ExpiryDate, SerialNo, Gs1Raw, LotId, SerialId)
    SELECT n.Id, t.Seq, t.Qty, t.QtyBase, t.LotCode, t.ProductionDate, t.ExpiryDate, t.SerialNo, t.Gs1Raw, t.LotId, t.SerialId
    FROM purch.GoodsReceiptLineTracking AS t
    JOIN purch.GoodsReceiptLine AS n ON n.ReversalOfLineId = t.LineId AND n.ReceiptId = @NewId;

    DECLARE @FullyReversed bit = CASE WHEN EXISTS (
        SELECT 1 FROM purch.GoodsReceiptLine AS l
        WHERE l.ReceiptId = @Id AND l.AcceptedQty > 0
          AND NOT EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS r WHERE r.ReversalOfLineId = l.Id)) THEN 0 ELSE 1 END;
    IF @FullyReversed = 1
        UPDATE purch.GoodsReceipt SET [Status] = 4, ReversedById = @NewId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId WHERE Id = @Id;

    EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.GoodsReceipt', @DocumentId = @NewId,
        @FromStatus = NULL, @ToStatus = 3, @Reason = @Reason, @UserId = @ActorId;
    IF @FullyReversed = 1
        EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.GoodsReceipt', @DocumentId = @Id,
            @FromStatus = 3, @ToStatus = 4, @Reason = @Reason, @UserId = @ActorId;

    SELECT @NewId AS Id, RowVersion, @FullyReversed AS FullyReversed FROM purch.GoodsReceipt WHERE Id = @NewId;
    SELECT l.ReversalOfLineId AS OldLineId, l.Id AS NewLineId FROM purch.GoodsReceiptLine AS l WHERE l.ReceiptId = @NewId;
    SELECT o.Id AS OldTrackingId, n.Id AS NewTrackingId, o.StockMovementId AS OldMovementId
    FROM purch.GoodsReceiptLineTracking AS n
    JOIN purch.GoodsReceiptLine AS nl ON nl.Id = n.LineId AND nl.ReceiptId = @NewId
    JOIN purch.GoodsReceiptLineTracking AS o ON o.LineId = nl.ReversalOfLineId AND o.Seq = n.Seq;
END;
