CREATE OR ALTER PROCEDURE sales.usp_DeliveryNote_Reverse
    @CompanyId int,
    @Header    nvarchar(max),
    @Lines     nvarchar(max),
    @UserId    int
AS
BEGIN
    -- Stornarea avizului nefacturat (02.03, V4 3.8; AV-STO): un aviz separat, validat direct (IsReversal = 1) sau, la refuzul de la livrare (Draft), in
    -- ciorna fara numar pana cand marfa ajunge inapoi (sales.usp_DeliveryNote_ValidateReversal), cu liniile si loturile originalului in cantitatile
    -- stornate (pozitive), pretul si TVA-ul originalului. Doar un aviz validat, nestornat integral (52201); motiv de tip 7 sau 8 (52013); cantitatea stornata
    -- nu trece de ce a ramas nefacturat si nestornat pe linie (52016) si pe lot (52019). Originalul stornat integral trece in Stornat (8) dupa legaturile
    -- REVERSE (sales.usp_DeliveryNote_MarkReversed), ca Nucleul sa-l vada inca validat.
    -- Intoarce antetul (Id, RowVersion), liniile (LineNo, Id) si loturile (Id, LineId, ReversalOfLotId).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @OriginalId bigint = JSON_VALUE(@Header, '$.ReversalOfId'), @ReasonId int = JSON_VALUE(@Header, '$.ReasonId'), @NewId bigint,
            @Draft bit = ISNULL(CAST(JSON_VALUE(@Header, '$.Draft') AS bit), 0);

    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @IsReversal bit, @IsInvoiceDelivery bit;
    SELECT @Status = [Status], @IsReversal = IsReversal, @IsInvoiceDelivery = IsInvoiceDelivery
    FROM sales.SalesDeliveryNote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @OriginalId AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Avizul nu există în firmă.', 1;
    IF @IsReversal = 1 OR @IsInvoiceDelivery = 1 OR @Status NOT IN (3, 6, 7)
        THROW 52201, N'Se stornează doar un aviz validat, nefacturat integral și nestornat integral.', 1;
    IF NOT EXISTS (SELECT 1 FROM sales.ReasonCode WHERE Id = @ReasonId AND Kind IN (7, 8) AND IsActive = 1)
        THROW 52013, N'Alegeți motivul stornării (anulare sau diferență la livrare).', 1;

    DECLARE @Req TABLE ([LineNo] smallint, ReversalOfLineId bigint PRIMARY KEY, Qty decimal(19,6), QtyBase decimal(19,6), NetAmount decimal(19,4),
                        VatAmount decimal(19,4), NetAmountRon decimal(19,4), VatAmountRon decimal(19,4), Lots nvarchar(max));
    INSERT INTO @Req
    SELECT [LineNo], ReversalOfLineId, Qty, QtyBase, NetAmount, VatAmount, NetAmountRon, VatAmountRon, Lots
    FROM OPENJSON(@Lines) WITH ([LineNo] smallint, ReversalOfLineId bigint, Qty decimal(19,6), QtyBase decimal(19,6), NetAmount decimal(19,4),
        VatAmount decimal(19,4), NetAmountRon decimal(19,4), VatAmountRon decimal(19,4), Lots nvarchar(max) AS JSON);

    IF EXISTS (SELECT 1 FROM @Req AS r WHERE NOT EXISTS (SELECT 1 FROM sales.SalesDeliveryNoteLine AS l WHERE l.Id = r.ReversalOfLineId
                                                                                            AND l.DeliveryNoteId = @OriginalId))
        THROW 52018, N'O linie stornată nu este a avizului.', 1;

    IF EXISTS (SELECT 1 FROM @Req AS r JOIN sales.SalesDeliveryNoteLine AS l ON l.Id = r.ReversalOfLineId
               WHERE r.QtyBase + ISNULL((SELECT SUM(x.QtyBase) FROM sales.SalesDeliveryNoteLine AS x WHERE x.ReversalOfLineId = l.Id), 0)
                     + ISNULL((SELECT SUM(k.Qty) FROM core.DocumentLink AS k WHERE k.SourceDocumentType = N'Sales.DeliveryNote' AND k.SourceLineId = l.Id
                                 AND k.ConsumptionGroup = 'INVOICE' AND k.State IN (1, 2)), 0)
                     + ISNULL((SELECT SUM(rl.UninvoicedQty) FROM sales.CustomerReturnLine AS rl WHERE rl.DeliveryNoteLineId = l.Id), 0) > l.QtyBase)
        THROW 52016, N'Cantitatea stornată depășește ce a rămas nefacturat și nestornat pe linia avizului; partea facturată se face retur (V6).', 1;

    DECLARE @LotReq TABLE (ReversalOfLineId bigint, ReversalOfLotId bigint PRIMARY KEY, QtyBase decimal(19,6));
    INSERT INTO @LotReq
    SELECT r.ReversalOfLineId, t.ReversalOfLotId, t.QtyBase
    FROM @Req AS r CROSS APPLY OPENJSON(r.Lots) WITH (ReversalOfLotId bigint, QtyBase decimal(19,6)) AS t;
    IF EXISTS (SELECT 1 FROM @LotReq AS q LEFT JOIN sales.SalesDeliveryNoteLot AS t ON t.Id = q.ReversalOfLotId AND t.LineId = q.ReversalOfLineId
               WHERE t.Id IS NULL OR q.QtyBase <= 0
                  OR q.QtyBase + ISNULL((SELECT SUM(x.QtyBase) FROM sales.SalesDeliveryNoteLot AS x WHERE x.ReversalOfLotId = t.Id), 0) > t.QtyBase)
       OR EXISTS (SELECT 1 FROM @Req AS r WHERE r.QtyBase <> ISNULL((SELECT SUM(q.QtyBase) FROM @LotReq AS q WHERE q.ReversalOfLineId = r.ReversalOfLineId), 0))
        THROW 52019, N'Loturile stornate nu corespund loturilor livrate pe linie.', 1;

    INSERT INTO sales.SalesDeliveryNote (CompanyId, TransactionTypeId, Number, DocDate, IsReversal, ReversalOfId, ReasonId, ReasonNote, PartnerId, DeliveryPointId,
        PayerPartnerId, WarehouseId, DepotId, CustomerOrderRef, CurrencyCode, ExchangeRate, ShippingMethodId, CarrierPartnerId, VehicleNo, TrailerNo, DriverName,
        DelegateName, DelegateIdDocument, NetAmount, VatAmount, TotalAmount, NetAmountRon, VatAmountRon, TotalAmountRon, PrintValues, [Status], CreatedBy,
        ValidatedAt, ValidatedBy)
    SELECT d.CompanyId, h.TransactionTypeId, h.Number, h.DocDate, 1, d.Id, h.ReasonId, h.ReasonNote, d.PartnerId, d.DeliveryPointId, d.PayerPartnerId,
        d.WarehouseId, d.DepotId, d.CustomerOrderRef, d.CurrencyCode, d.ExchangeRate, d.ShippingMethodId, d.CarrierPartnerId, d.VehicleNo, d.TrailerNo,
        d.DriverName, d.DelegateName, d.DelegateIdDocument, h.NetAmount, h.VatAmount, h.NetAmount + h.VatAmount, h.NetAmountRon, h.VatAmountRon,
        h.NetAmountRon + h.VatAmountRon, d.PrintValues, CASE WHEN @Draft = 1 THEN 1 ELSE 3 END, @UserId,
        CASE WHEN @Draft = 1 THEN NULL ELSE SYSUTCDATETIME() END, CASE WHEN @Draft = 1 THEN NULL ELSE @UserId END
    FROM sales.SalesDeliveryNote AS d
    CROSS JOIN OPENJSON(@Header) WITH (TransactionTypeId int, Number nvarchar(30), DocDate date, ReasonId int, ReasonNote nvarchar(500),
        NetAmount decimal(19,4), VatAmount decimal(19,4), NetAmountRon decimal(19,4), VatAmountRon decimal(19,4)) AS h
    WHERE d.Id = @OriginalId;
    SET @NewId = SCOPE_IDENTITY();

    INSERT INTO sales.SalesDeliveryNoteLine (DeliveryNoteId, [LineNo], SalesOrderLineId, ReversalOfLineId, ItemVariantId, UomId, Qty, QtyBase, ListPrice,
        UnitPrice, DiscountPct, VatRateId, VatPercent, NetAmount, VatAmount, NetAmountRon, VatAmountRon, CustomerItemCode, MinShelfLifeDays)
    SELECT @NewId, r.[LineNo], l.SalesOrderLineId, l.Id, l.ItemVariantId, l.UomId, r.Qty, r.QtyBase, l.ListPrice, l.UnitPrice, l.DiscountPct, l.VatRateId,
        l.VatPercent, r.NetAmount, r.VatAmount, r.NetAmountRon, r.VatAmountRon, l.CustomerItemCode, l.MinShelfLifeDays
    FROM @Req AS r JOIN sales.SalesDeliveryNoteLine AS l ON l.Id = r.ReversalOfLineId;

    INSERT INTO sales.SalesDeliveryNoteLot (LineId, LotId, SerialId, LotCode, ExpiryDate, QtyBase, ReversalOfLotId, UnitCostRon)
    SELECT n.Id, t.LotId, t.SerialId, t.LotCode, t.ExpiryDate, q.QtyBase, t.Id, t.UnitCostRon
    FROM @LotReq AS q
    JOIN sales.SalesDeliveryNoteLot AS t ON t.Id = q.ReversalOfLotId
    JOIN sales.SalesDeliveryNoteLine AS n ON n.DeliveryNoteId = @NewId AND n.ReversalOfLineId = q.ReversalOfLineId;

    UPDATE sales.SalesDeliveryNote SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @OriginalId;

    COMMIT;
    SELECT Id, RowVersion FROM sales.SalesDeliveryNote WHERE Id = @NewId;
    SELECT [LineNo], Id FROM sales.SalesDeliveryNoteLine WHERE DeliveryNoteId = @NewId;
    SELECT t.Id, t.LineId, t.ReversalOfLotId FROM sales.SalesDeliveryNoteLot AS t JOIN sales.SalesDeliveryNoteLine AS l ON l.Id = t.LineId
    WHERE l.DeliveryNoteId = @NewId;
END;
