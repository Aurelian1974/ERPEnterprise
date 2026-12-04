CREATE OR ALTER PROCEDURE sales.usp_Quote_ApplyVersion
    @Id     bigint,
    @Header nvarchar(max),
    @Lines  nvarchar(max),
    @UserId int
AS
BEGIN
    -- Scrie continutul ofertei (02.03, V3 3.1, 3.3), comun ciornei (usp_Quote_Save) si reviziei (usp_Quote_Revise); apelantul a verificat starea,
    -- versiunea si vizibilitatea. @Header: campurile antetului si totalurile calculate de aplicatie (SP-13); @Lines: liniile cu livrarile (Schedules),
    -- identificate prin LineNo: liniile existente se actualizeaza pe loc (Id-ul lor ramane, rezervarile provizorii il folosesc), cele noi se adauga, cele
    -- lipsa se sterg. Referinte nevalide: 52018 (varianta, UM, cota), 52009 (punctul de livrare al altui client), 52209 (contactul altui client),
    -- 52213 (suma livrarilor diferita de cantitate), 52210 (livrare inaintea datei ofertei), 52019 (date nevalide).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @PartnerId int, @DocDate date, @ContactId int, @DeliveryPointId int, @CompanyId int;
    SELECT @CompanyId = CompanyId, @PartnerId = PartnerId, @DocDate = DocDate FROM sales.SalesQuote WHERE Id = @Id;
    SELECT @ContactId = ContactId, @DeliveryPointId = DeliveryPointId
    FROM OPENJSON(@Header) WITH (ContactId int '$.ContactId', DeliveryPointId int '$.DeliveryPointId');

    IF @ContactId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.PartnerContact WHERE Id = @ContactId AND PartnerId = @PartnerId)
        THROW 52209, N'Persoana de contact nu este a clientului ofertei.', 1;
    IF @DeliveryPointId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.CustomerDeliveryPoint WHERE Id = @DeliveryPointId AND PartnerId = @PartnerId
                                                     AND CompanyId = @CompanyId AND IsActive = 1)
        THROW 52009, N'Punctul de livrare nu este al clientului în firmă sau este inactiv.', 1;

    UPDATE q SET
        ContactId = h.ContactId, QuoteEmail = h.QuoteEmail, DeliveryPointId = h.DeliveryPointId, SalesAgentId = h.SalesAgentId, SalesChannelId = h.SalesChannelId,
        CustomerRfqRef = h.CustomerRfqRef, CustomerRfqDate = h.CustomerRfqDate, RfqSource = h.RfqSource, PriceListId = h.PriceListId, PriceDate = h.PriceDate,
        PaymentTermDays = h.PaymentTermDays, PaymentMethodId = h.PaymentMethodId, ShippingMethodId = h.ShippingMethodId, Incoterm = h.Incoterm,
        IncotermPlace = h.IncotermPlace, WarehouseId = h.WarehouseId, RequestedDate = h.RequestedDate, ValidUntil = h.ValidUntil, TentativeReserve = h.TentativeReserve,
        NextFollowUpDate = h.NextFollowUpDate, NoteToCustomer = h.NoteToCustomer, InternalNote = h.InternalNote,
        ListAmount = h.ListAmount, DiscountAmount = h.DiscountAmount, NetAmount = h.NetAmount, VatAmount = h.VatAmount, TotalAmount = h.TotalAmount,
        NetAmountRon = h.NetAmountRon, MaxNetAmount = h.MaxNetAmount, MaxNetAmountRon = h.MaxNetAmountRon, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM sales.SalesQuote AS q
    CROSS APPLY OPENJSON(@Header) WITH (
        ContactId int '$.ContactId', QuoteEmail nvarchar(254) '$.QuoteEmail', DeliveryPointId int '$.DeliveryPointId', SalesAgentId int '$.SalesAgentId',
        SalesChannelId int '$.SalesChannelId', CustomerRfqRef nvarchar(50) '$.CustomerRfqRef', CustomerRfqDate date '$.CustomerRfqDate', RfqSource tinyint '$.RfqSource',
        PriceListId int '$.PriceListId', PriceDate date '$.PriceDate', PaymentTermDays smallint '$.PaymentTermDays', PaymentMethodId int '$.PaymentMethodId',
        ShippingMethodId int '$.ShippingMethodId', Incoterm char(3) '$.Incoterm', IncotermPlace nvarchar(100) '$.IncotermPlace', WarehouseId int '$.WarehouseId',
        RequestedDate date '$.RequestedDate', ValidUntil date '$.ValidUntil', TentativeReserve bit '$.TentativeReserve', NextFollowUpDate date '$.NextFollowUpDate',
        NoteToCustomer nvarchar(2000) '$.NoteToCustomer', InternalNote nvarchar(2000) '$.InternalNote',
        ListAmount decimal(19,4) '$.Totals.ListAmount', DiscountAmount decimal(19,4) '$.Totals.DiscountAmount', NetAmount decimal(19,4) '$.Totals.NetAmount',
        VatAmount decimal(19,4) '$.Totals.VatAmount', TotalAmount decimal(19,4) '$.Totals.TotalAmount', NetAmountRon decimal(19,4) '$.Totals.NetAmountRon',
        MaxNetAmount decimal(19,4) '$.Totals.MaxNetAmount', MaxNetAmountRon decimal(19,4) '$.Totals.MaxNetAmountRon') AS h
    WHERE q.Id = @Id;

    CREATE TABLE #L (
        [LineNo] smallint NOT NULL PRIMARY KEY, LineKind tinyint NOT NULL, ItemVariantId int NULL, UomId int NULL, Qty decimal(19,6) NULL, QtyBase decimal(19,6) NULL,
        [Description] nvarchar(1000) NULL, AlternativeGroup nvarchar(2) NULL, IsPrincipal bit NOT NULL, IsOptional bit NOT NULL, ListPrice decimal(19,6) NULL,
        PriceListId int NULL, PriceListLineId bigint NULL, UnitPrice decimal(19,6) NULL, ManualDiscountPct decimal(9,4) NOT NULL, IsPriceOverridden bit NOT NULL,
        VatRateId int NULL, VatPercent decimal(9,4) NULL, NetAmount decimal(19,4) NOT NULL, VatAmount decimal(19,4) NOT NULL, CustomerItemCode nvarchar(50) NULL,
        LeadTimeText nvarchar(200) NULL, Schedules nvarchar(max) NULL);
    INSERT INTO #L
    SELECT [LineNo], LineKind, ItemVariantId, UomId, Qty, QtyBase, [Description], AlternativeGroup, ISNULL(IsPrincipal, 1), ISNULL(IsOptional, 0), ListPrice, PriceListId,
           PriceListLineId, UnitPrice, ISNULL(ManualDiscountPct, 0), ISNULL(IsPriceOverridden, 0), VatRateId, VatPercent, ISNULL(NetAmount, 0), ISNULL(VatAmount, 0),
           CustomerItemCode, LeadTimeText, Schedules
    FROM OPENJSON(@Lines) WITH (
        [LineNo] smallint '$.LineNo', LineKind tinyint '$.LineKind', ItemVariantId int '$.ItemVariantId', UomId int '$.UomId', Qty decimal(19,6) '$.Qty',
        QtyBase decimal(19,6) '$.QtyBase', [Description] nvarchar(1000) '$.Description', AlternativeGroup nvarchar(2) '$.AlternativeGroup', IsPrincipal bit '$.IsPrincipal',
        IsOptional bit '$.IsOptional', ListPrice decimal(19,6) '$.ListPrice', PriceListId int '$.PriceListId', PriceListLineId bigint '$.PriceListLineId',
        UnitPrice decimal(19,6) '$.UnitPrice', ManualDiscountPct decimal(9,4) '$.ManualDiscountPct', IsPriceOverridden bit '$.IsPriceOverridden',
        VatRateId int '$.VatRateId', VatPercent decimal(9,4) '$.VatPercent', NetAmount decimal(19,4) '$.NetAmount', VatAmount decimal(19,4) '$.VatAmount',
        CustomerItemCode nvarchar(50) '$.CustomerItemCode', LeadTimeText nvarchar(200) '$.LeadTimeText', Schedules nvarchar(max) '$.Schedules' AS JSON);

    IF NOT EXISTS (SELECT 1 FROM #L)
        THROW 52019, N'Oferta trebuie să aibă cel puțin o linie.', 1;
    IF EXISTS (SELECT 1 FROM #L WHERE (LineKind = 1 AND (ItemVariantId IS NULL OR UomId IS NULL OR Qty IS NULL OR Qty <= 0 OR QtyBase IS NULL OR QtyBase <= 0
                                                           OR VatRateId IS NULL))
                                   OR (LineKind = 2 AND [Description] IS NULL) OR LineKind NOT IN (1, 2))
        THROW 52019, N'O linie are articolul, UM-ul, cantitatea sau cota de TVA nevalide.', 1;
    IF EXISTS (SELECT 1 FROM #L AS l WHERE l.LineKind = 1 AND NOT EXISTS (SELECT 1 FROM core.ItemVariant AS v WHERE v.Id = l.ItemVariantId))
        THROW 52018, N'O linie are o variantă de articol inexistentă.', 1;

    CREATE TABLE #S ([LineNo] smallint NOT NULL, Seq smallint NOT NULL, RequestedDate date NOT NULL, Qty decimal(19,6) NOT NULL, PRIMARY KEY ([LineNo], Seq));
    INSERT INTO #S
    SELECT l.[LineNo], s.Seq, s.RequestedDate, s.Qty
    FROM #L AS l CROSS APPLY OPENJSON(l.Schedules) WITH (Seq smallint '$.Seq', RequestedDate date '$.RequestedDate', Qty decimal(19,6) '$.Qty') AS s
    WHERE l.LineKind = 1;
    IF EXISTS (SELECT 1 FROM #S WHERE Qty <= 0)
        THROW 52019, N'Cantitatea unei livrări trebuie să fie pozitivă.', 1;
    IF EXISTS (SELECT 1 FROM #S WHERE RequestedDate < @DocDate)
        THROW 52210, N'O livrare cerută este înaintea datei ofertei.', 1;
    IF EXISTS (SELECT 1 FROM #L AS l WHERE l.LineKind = 1 AND l.Qty <> ISNULL((SELECT SUM(s.Qty) FROM #S AS s WHERE s.[LineNo] = l.[LineNo]), 0))
        THROW 52213, N'Suma cantităților pe livrări diferă de cantitatea liniei.', 1;

    -- Liniile scoase: livrarile, apoi linia (liniile de bonus legate de ele isi pierd sursa).
    DELETE s FROM sales.SalesQuoteSchedule AS s JOIN sales.SalesQuoteLine AS l ON l.Id = s.LineId
    WHERE l.QuoteId = @Id;
    UPDATE sales.SalesQuoteLine SET ParentLineId = NULL
    WHERE QuoteId = @Id AND ParentLineId IN (SELECT x.Id FROM sales.SalesQuoteLine AS x WHERE x.QuoteId = @Id AND x.[LineNo] NOT IN (SELECT [LineNo] FROM #L));
    DELETE FROM sales.SalesQuoteLine WHERE QuoteId = @Id AND [LineNo] NOT IN (SELECT [LineNo] FROM #L);

    UPDATE q SET LineKind = l.LineKind, ItemVariantId = l.ItemVariantId, UomId = l.UomId, Qty = l.Qty, QtyBase = l.QtyBase, [Description] = l.[Description],
        AlternativeGroup = l.AlternativeGroup, IsPrincipal = l.IsPrincipal, IsOptional = l.IsOptional, ListPrice = l.ListPrice, PriceListId = l.PriceListId,
        PriceListLineId = l.PriceListLineId, UnitPrice = l.UnitPrice, ManualDiscountPct = l.ManualDiscountPct, IsPriceOverridden = l.IsPriceOverridden,
        VatRateId = l.VatRateId, VatPercent = l.VatPercent, NetAmount = l.NetAmount, VatAmount = l.VatAmount, CustomerItemCode = l.CustomerItemCode,
        LeadTimeText = l.LeadTimeText
    FROM sales.SalesQuoteLine AS q JOIN #L AS l ON l.[LineNo] = q.[LineNo]
    WHERE q.QuoteId = @Id;

    INSERT INTO sales.SalesQuoteLine (QuoteId, [LineNo], LineKind, ItemVariantId, UomId, Qty, QtyBase, [Description], AlternativeGroup, IsPrincipal, IsOptional, ListPrice,
        PriceListId, PriceListLineId, UnitPrice, ManualDiscountPct, IsPriceOverridden, VatRateId, VatPercent, NetAmount, VatAmount, CustomerItemCode, LeadTimeText)
    SELECT @Id, l.[LineNo], l.LineKind, l.ItemVariantId, l.UomId, l.Qty, l.QtyBase, l.[Description], l.AlternativeGroup, l.IsPrincipal, l.IsOptional, l.ListPrice,
           l.PriceListId, l.PriceListLineId, l.UnitPrice, l.ManualDiscountPct, l.IsPriceOverridden, l.VatRateId, l.VatPercent, l.NetAmount, l.VatAmount,
           l.CustomerItemCode, l.LeadTimeText
    FROM #L AS l
    WHERE NOT EXISTS (SELECT 1 FROM sales.SalesQuoteLine AS q WHERE q.QuoteId = @Id AND q.[LineNo] = l.[LineNo]);

    INSERT INTO sales.SalesQuoteSchedule (LineId, Seq, RequestedDate, Qty)
    SELECT q.Id, s.Seq, s.RequestedDate, s.Qty
    FROM #S AS s JOIN sales.SalesQuoteLine AS q ON q.QuoteId = @Id AND q.[LineNo] = s.[LineNo];
END;
