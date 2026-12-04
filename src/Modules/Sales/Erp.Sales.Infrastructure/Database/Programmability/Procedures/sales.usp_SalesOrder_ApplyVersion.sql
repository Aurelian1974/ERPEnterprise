CREATE OR ALTER PROCEDURE sales.usp_SalesOrder_ApplyVersion
    @Id     bigint,
    @Header nvarchar(max),
    @Lines  nvarchar(max),
    @UserId int
AS
BEGIN
    -- Scrie continutul comenzii (02.03, V3 3.4–3.6), comun ciornei (usp_SalesOrder_Save) si reviziei (usp_SalesOrder_Revise); apelantul a verificat starea,
    -- versiunea si vizibilitatea. @Header: antetul si totalurile calculate de aplicatie (SP-13); @Lines: liniile cu livrarile (Schedules), identificate prin
    -- LineNo: liniile existente se actualizeaza pe loc (Id-ul lor ramane: rezervarile si legaturile il folosesc), cele noi se adauga, cele lipsa se sterg.
    -- Livrarile se rescriu. Referinte nevalide: 52018, 52009 (punctul de livrare al altui client), 52213 (suma livrarilor), 52210 (livrare inaintea datei),
    -- 52019 (date nevalide); linia inchisa partial nu scade sub partea inchisa (52215).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @PartnerId int, @DocDate date, @CompanyId int, @DeliveryPointId int;
    SELECT @CompanyId = CompanyId, @PartnerId = PartnerId, @DocDate = DocDate FROM sales.SalesOrder WHERE Id = @Id;
    SET @DeliveryPointId = JSON_VALUE(@Header, '$.DeliveryPointId');
    IF @DeliveryPointId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.CustomerDeliveryPoint WHERE Id = @DeliveryPointId AND PartnerId = @PartnerId
                                                     AND CompanyId = @CompanyId AND IsActive = 1)
        THROW 52009, N'Punctul de livrare nu este al clientului în firmă sau este inactiv.', 1;

    UPDATE o SET
        DeliveryPointId = h.DeliveryPointId, PayerPartnerId = h.PayerPartnerId, SalesAgentId = h.SalesAgentId, SalesChannelId = h.SalesChannelId,
        CustomerOrderRef = h.CustomerOrderRef, CustomerOrderDate = h.CustomerOrderDate, ExchangeRate = h.ExchangeRate, PriceListId = h.PriceListId,
        PriceDate = h.PriceDate, PaymentTermDays = h.PaymentTermDays, PaymentMethodId = h.PaymentMethodId, ShippingMethodId = h.ShippingMethodId,
        Incoterm = h.Incoterm, IncotermPlace = h.IncotermPlace, RequestedDate = h.RequestedDate, AllowPartialDelivery = h.AllowPartialDelivery,
        ReservationPriority = h.ReservationPriority, AdvancePct = h.AdvancePct, NoteToCustomer = h.NoteToCustomer, NoteToWarehouse = h.NoteToWarehouse,
        InternalNote = h.InternalNote, ListAmount = h.ListAmount, DiscountAmount = h.DiscountAmount, NetAmount = h.NetAmount, VatAmount = h.VatAmount,
        TotalAmount = h.TotalAmount, NetAmountRon = h.NetAmountRon, TotalAmountRon = h.TotalAmountRon, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM sales.SalesOrder AS o
    CROSS APPLY OPENJSON(@Header) WITH (
        DeliveryPointId int '$.DeliveryPointId', PayerPartnerId int '$.PayerPartnerId', SalesAgentId int '$.SalesAgentId', SalesChannelId int '$.SalesChannelId',
        CustomerOrderRef nvarchar(50) '$.CustomerOrderRef', CustomerOrderDate date '$.CustomerOrderDate', ExchangeRate decimal(19,6) '$.ExchangeRate',
        PriceListId int '$.PriceListId', PriceDate date '$.PriceDate', PaymentTermDays smallint '$.PaymentTermDays', PaymentMethodId int '$.PaymentMethodId',
        ShippingMethodId int '$.ShippingMethodId', Incoterm char(3) '$.Incoterm', IncotermPlace nvarchar(100) '$.IncotermPlace', RequestedDate date '$.RequestedDate',
        AllowPartialDelivery bit '$.AllowPartialDelivery', ReservationPriority tinyint '$.ReservationPriority', AdvancePct decimal(9,4) '$.AdvancePct',
        NoteToCustomer nvarchar(1000) '$.NoteToCustomer', NoteToWarehouse nvarchar(1000) '$.NoteToWarehouse', InternalNote nvarchar(1000) '$.InternalNote',
        ListAmount decimal(19,4) '$.Totals.ListAmount', DiscountAmount decimal(19,4) '$.Totals.DiscountAmount', NetAmount decimal(19,4) '$.Totals.NetAmount',
        VatAmount decimal(19,4) '$.Totals.VatAmount', TotalAmount decimal(19,4) '$.Totals.TotalAmount', NetAmountRon decimal(19,4) '$.Totals.NetAmountRon',
        TotalAmountRon decimal(19,4) '$.Totals.TotalAmountRon') AS h
    WHERE o.Id = @Id;

    CREATE TABLE #L (
        [LineNo] smallint NOT NULL PRIMARY KEY, LineKind tinyint NOT NULL, ItemVariantId int NULL, UomId int NULL, Qty decimal(19,6) NULL, QtyBase decimal(19,6) NULL,
        [Description] nvarchar(1000) NULL, ListPrice decimal(19,6) NULL, PriceListId int NULL, PriceListLineId bigint NULL, UnitPrice decimal(19,6) NULL,
        ManualDiscountPct decimal(9,4) NOT NULL, IsPriceOverridden bit NOT NULL, VatRateId int NULL, VatPercent decimal(9,4) NULL, NetAmount decimal(19,4) NOT NULL,
        VatAmount decimal(19,4) NOT NULL, WarehouseId int NULL, QuoteLineId bigint NULL, CustomerItemCode nvarchar(50) NULL, MinShelfLifeDays smallint NULL,
        Schedules nvarchar(max) NULL);
    INSERT INTO #L
    SELECT [LineNo], LineKind, ItemVariantId, UomId, Qty, QtyBase, [Description], ListPrice, PriceListId, PriceListLineId, UnitPrice, ISNULL(ManualDiscountPct, 0),
           ISNULL(IsPriceOverridden, 0), VatRateId, VatPercent, ISNULL(NetAmount, 0), ISNULL(VatAmount, 0), WarehouseId, QuoteLineId, CustomerItemCode,
           MinShelfLifeDays, Schedules
    FROM OPENJSON(@Lines) WITH (
        [LineNo] smallint '$.LineNo', LineKind tinyint '$.LineKind', ItemVariantId int '$.ItemVariantId', UomId int '$.UomId', Qty decimal(19,6) '$.Qty',
        QtyBase decimal(19,6) '$.QtyBase', [Description] nvarchar(1000) '$.Description', ListPrice decimal(19,6) '$.ListPrice', PriceListId int '$.PriceListId',
        PriceListLineId bigint '$.PriceListLineId', UnitPrice decimal(19,6) '$.UnitPrice', ManualDiscountPct decimal(9,4) '$.ManualDiscountPct',
        IsPriceOverridden bit '$.IsPriceOverridden', VatRateId int '$.VatRateId', VatPercent decimal(9,4) '$.VatPercent', NetAmount decimal(19,4) '$.NetAmount',
        VatAmount decimal(19,4) '$.VatAmount', WarehouseId int '$.WarehouseId', QuoteLineId bigint '$.QuoteLineId', CustomerItemCode nvarchar(50) '$.CustomerItemCode',
        MinShelfLifeDays smallint '$.MinShelfLifeDays', Schedules nvarchar(max) '$.Schedules' AS JSON);

    IF NOT EXISTS (SELECT 1 FROM #L)
        THROW 52019, N'Comanda trebuie să aibă cel puțin o linie.', 1;
    IF EXISTS (SELECT 1 FROM #L WHERE (LineKind = 1 AND (ItemVariantId IS NULL OR UomId IS NULL OR Qty IS NULL OR Qty <= 0 OR QtyBase IS NULL OR QtyBase <= 0
                                                           OR VatRateId IS NULL))
                                   OR (LineKind = 2 AND [Description] IS NULL) OR LineKind NOT IN (1, 2))
        THROW 52019, N'O linie are articolul, UM-ul, cantitatea sau cota de TVA nevalide.', 1;
    IF EXISTS (SELECT 1 FROM #L AS l WHERE l.LineKind = 1 AND NOT EXISTS (SELECT 1 FROM core.ItemVariant AS v WHERE v.Id = l.ItemVariantId))
        THROW 52018, N'O linie are o variantă de articol inexistentă.', 1;
    -- Partea luata a liniei: inchisa manual, livrata net, din avizele in ciorna si in pregatire pe dispozitii (V4 3.3, 3.1); linia nu scade sub ea, nu-si schimba articolul si nu se scoate.
    IF EXISTS (SELECT 1 FROM #L AS l JOIN sales.SalesOrderLine AS o ON o.SalesOrderId = @Id AND o.[LineNo] = l.[LineNo]
               LEFT JOIN sales.fn_SalesOrderLineDelivery(@CompanyId) AS dv ON dv.SalesOrderLineId = o.Id
               WHERE o.ClosedQtyBase + ISNULL(dv.DeliveredQtyBase, 0) + ISNULL(dv.DraftQtyBase, 0) + ISNULL(dv.PreparingQtyBase, 0) + ISNULL(dv.ReversedQtyBase, 0) > 0
                 AND (l.LineKind <> 1 OR l.ItemVariantId <> o.ItemVariantId
                      OR l.QtyBase < o.ClosedQtyBase + ISNULL(dv.DeliveredQtyBase, 0) + ISNULL(dv.DraftQtyBase, 0) + ISNULL(dv.PreparingQtyBase, 0)))
        THROW 52215, N'O linie închisă parțial sau livrată nu-și schimbă articolul și nu scade sub partea închisă și livrată.', 1;
    IF EXISTS (SELECT 1 FROM sales.SalesOrderLine AS o LEFT JOIN sales.fn_SalesOrderLineDelivery(@CompanyId) AS dv ON dv.SalesOrderLineId = o.Id
               WHERE o.SalesOrderId = @Id AND o.ClosedQtyBase + ISNULL(dv.DeliveredQtyBase, 0) + ISNULL(dv.DraftQtyBase, 0) + ISNULL(dv.PreparingQtyBase, 0) + ISNULL(dv.ReversedQtyBase, 0) > 0
                 AND o.[LineNo] NOT IN (SELECT [LineNo] FROM #L))
        THROW 52215, N'O linie închisă parțial sau livrată nu se scoate din comandă.', 1;

    CREATE TABLE #S ([LineNo] smallint NOT NULL, Seq smallint NOT NULL, RequestedDate date NOT NULL, Qty decimal(19,6) NOT NULL, QtyBase decimal(19,6) NOT NULL,
        PromisedDate date NULL, IsPromiseManual bit NOT NULL, PRIMARY KEY ([LineNo], Seq));
    INSERT INTO #S
    SELECT l.[LineNo], s.Seq, s.RequestedDate, s.Qty, s.QtyBase, s.PromisedDate, ISNULL(s.IsPromiseManual, 0)
    FROM #L AS l CROSS APPLY OPENJSON(l.Schedules) WITH (Seq smallint '$.Seq', RequestedDate date '$.RequestedDate', Qty decimal(19,6) '$.Qty',
        QtyBase decimal(19,6) '$.QtyBase', PromisedDate date '$.PromisedDate', IsPromiseManual bit '$.IsPromiseManual') AS s
    WHERE l.LineKind = 1;
    IF EXISTS (SELECT 1 FROM #S WHERE Qty <= 0 OR QtyBase <= 0)
        THROW 52019, N'Cantitatea unei livrări trebuie să fie pozitivă.', 1;
    IF EXISTS (SELECT 1 FROM #S WHERE RequestedDate < @DocDate)
        THROW 52210, N'O livrare cerută este înaintea datei comenzii.', 1;
    IF EXISTS (SELECT 1 FROM #L AS l WHERE l.LineKind = 1 AND (l.Qty <> ISNULL((SELECT SUM(s.Qty) FROM #S AS s WHERE s.[LineNo] = l.[LineNo]), 0)
                                                              OR l.QtyBase <> ISNULL((SELECT SUM(s.QtyBase) FROM #S AS s WHERE s.[LineNo] = l.[LineNo]), 0)))
        THROW 52213, N'Suma cantităților pe livrări diferă de cantitatea liniei.', 1;

    DELETE s FROM sales.SalesOrderSchedule AS s JOIN sales.SalesOrderLine AS l ON l.Id = s.LineId WHERE l.SalesOrderId = @Id;
    DELETE FROM sales.SalesOrderLine WHERE SalesOrderId = @Id AND [LineNo] NOT IN (SELECT [LineNo] FROM #L);

    UPDATE o SET LineKind = l.LineKind, ItemVariantId = l.ItemVariantId, UomId = l.UomId, Qty = l.Qty, QtyBase = l.QtyBase, [Description] = l.[Description],
        ListPrice = l.ListPrice, PriceListId = l.PriceListId, PriceListLineId = l.PriceListLineId, UnitPrice = l.UnitPrice, ManualDiscountPct = l.ManualDiscountPct,
        IsPriceOverridden = l.IsPriceOverridden, VatRateId = l.VatRateId, VatPercent = l.VatPercent, NetAmount = l.NetAmount, VatAmount = l.VatAmount,
        WarehouseId = l.WarehouseId, QuoteLineId = l.QuoteLineId, CustomerItemCode = l.CustomerItemCode, MinShelfLifeDays = l.MinShelfLifeDays
    FROM sales.SalesOrderLine AS o JOIN #L AS l ON l.[LineNo] = o.[LineNo]
    WHERE o.SalesOrderId = @Id;

    INSERT INTO sales.SalesOrderLine (SalesOrderId, [LineNo], LineKind, ItemVariantId, UomId, Qty, QtyBase, [Description], ListPrice, PriceListId, PriceListLineId,
        UnitPrice, ManualDiscountPct, IsPriceOverridden, VatRateId, VatPercent, NetAmount, VatAmount, WarehouseId, QuoteLineId, CustomerItemCode, MinShelfLifeDays)
    SELECT @Id, l.[LineNo], l.LineKind, l.ItemVariantId, l.UomId, l.Qty, l.QtyBase, l.[Description], l.ListPrice, l.PriceListId, l.PriceListLineId, l.UnitPrice,
           l.ManualDiscountPct, l.IsPriceOverridden, l.VatRateId, l.VatPercent, l.NetAmount, l.VatAmount, l.WarehouseId, l.QuoteLineId, l.CustomerItemCode,
           l.MinShelfLifeDays
    FROM #L AS l
    WHERE NOT EXISTS (SELECT 1 FROM sales.SalesOrderLine AS o WHERE o.SalesOrderId = @Id AND o.[LineNo] = l.[LineNo]);

    INSERT INTO sales.SalesOrderSchedule (LineId, Seq, RequestedDate, Qty, QtyBase, PromisedDate, IsPromiseManual)
    SELECT o.Id, s.Seq, s.RequestedDate, s.Qty, s.QtyBase, s.PromisedDate, s.IsPromiseManual
    FROM #S AS s JOIN sales.SalesOrderLine AS o ON o.SalesOrderId = @Id AND o.[LineNo] = s.[LineNo];
END;
