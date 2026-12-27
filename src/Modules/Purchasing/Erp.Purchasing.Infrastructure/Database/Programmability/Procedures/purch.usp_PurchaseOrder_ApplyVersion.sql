CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrder_ApplyVersion
    @OrderId  bigint,
    @Header   nvarchar(max),
    @Lines    nvarchar(max),
    @Explicit bit,
    @ActorId  int
AS
BEGIN
    -- SP-25, exceptie: procedura interna: apelantul a filtrat documentul pe firma, in aceeasi tranzactie.
    -- Procedura interna (apelata de usp_PurchaseOrder_Revise si usp_PurchaseOrder_RestoreRevision): pune continutul unei versiuni peste comanda, pe loc.
    -- Liniile se potrivesc dupa LineNumber si se actualizeaza (legaturile din aval raman valabile); liniile noi se adauga; livrarile se refac. Cu @Explicit = 0
    -- (revizie), confirmarile se pastreaza doar pe livrarile si preturile nemodificate, iar fara confirmare ceruta tot ce e comandat ramane confirmat la
    -- datele cerute; cu @Explicit = 1 (refacerea versiunii anterioare) valorile confirmate vin din JSON, iar liniile lipsa din JSON se sterg (erau adaugate
    -- de revizia refuzata, deci nu au legaturi). @Header = {RequestedDate, PaymentTermDays, AdvancePct, Incoterm, IncotermPlace, TransportModeCode,
    -- SupplierEmail, Language, NoteToSupplier, InternalNote, NetAmount, VatAmount, TotalAmount, NetAmountRon}; @Lines ca la usp_PurchaseOrder_Save, plus
    -- ConfirmedUnitPrice, ConfirmationState si, pe livrari, ConfirmedDate si ConfirmedQty. Adresa goala din @Header inseamna lipsa, ca la usp_PurchaseOrder_Save.
    -- Cifrele (SP-29): PriceSource 1 contract, 2 lista, 3 ultimul pret, 4 oferta acceptata, 5 manual; ConfirmationState 0 neconfirmata, 1 conform, 2 diferente
    -- acceptate, 3 diferente de decis.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @AutoConfirm bit = (SELECT CASE WHEN ConfirmationRequired = 0 THEN 1 ELSE 0 END FROM purch.PurchaseOrder WHERE Id = @OrderId);

    CREATE TABLE #New (
        LineNumber smallint NOT NULL PRIMARY KEY, ItemVariantId int NOT NULL, UomId int NOT NULL, Qty decimal(19,6) NOT NULL, QtyBase decimal(19,6) NOT NULL,
        UnitPrice decimal(19,6) NOT NULL, DiscountPct decimal(9,4) NOT NULL, PriceSource tinyint NOT NULL, PriceListLineId int NULL, ProposedUnitPrice decimal(19,6) NULL,
        PriceReason nvarchar(500) NULL, VatRateId int NOT NULL, NetAmount decimal(19,4) NOT NULL, SupplierItemCode nvarchar(100) NULL, CostCenterId int NULL, ProjectId int NULL,
        ConfirmedUnitPrice decimal(19,6) NULL, ConfirmationState tinyint NULL, Schedules nvarchar(max) NULL);
    INSERT INTO #New
    SELECT LineNumber, ItemVariantId, UomId, Qty, QtyBase, UnitPrice, ISNULL(DiscountPct, 0), ISNULL(PriceSource, 5), PriceListLineId, ProposedUnitPrice,
           NULLIF(LTRIM(RTRIM(PriceReason)), N''), VatRateId, NetAmount, NULLIF(LTRIM(RTRIM(SupplierItemCode)), N''), CostCenterId, ProjectId, ConfirmedUnitPrice,
           ConfirmationState, Schedules
    FROM OPENJSON(@Lines) WITH (
        LineNumber smallint '$.LineNumber', ItemVariantId int '$.ItemVariantId', UomId int '$.UomId', Qty decimal(19,6) '$.Qty', QtyBase decimal(19,6) '$.QtyBase',
        UnitPrice decimal(19,6) '$.UnitPrice', DiscountPct decimal(9,4) '$.DiscountPct', PriceSource tinyint '$.PriceSource', PriceListLineId int '$.PriceListLineId',
        ProposedUnitPrice decimal(19,6) '$.ProposedUnitPrice', PriceReason nvarchar(500) '$.PriceReason', VatRateId int '$.VatRateId', NetAmount decimal(19,4) '$.NetAmount',
        SupplierItemCode nvarchar(100) '$.SupplierItemCode', CostCenterId int '$.CostCenterId', ProjectId int '$.ProjectId',
        ConfirmedUnitPrice decimal(19,6) '$.ConfirmedUnitPrice', ConfirmationState tinyint '$.ConfirmationState', Schedules nvarchar(max) '$.Schedules' AS JSON);

    CREATE TABLE #NewSched (LineNumber smallint NOT NULL, Seq smallint NOT NULL, RequestedDate date NOT NULL, Qty decimal(19,6) NOT NULL, ConfirmedDate date NULL,
        ConfirmedQty decimal(19,6) NULL, PRIMARY KEY (LineNumber, Seq));
    INSERT INTO #NewSched (LineNumber, Seq, RequestedDate, Qty, ConfirmedDate, ConfirmedQty)
    SELECT n.LineNumber, s.Seq, s.RequestedDate, s.Qty, s.ConfirmedDate, s.ConfirmedQty
    FROM #New AS n CROSS APPLY OPENJSON(n.Schedules) WITH (Seq smallint '$.Seq', RequestedDate date '$.RequestedDate', Qty decimal(19,6) '$.Qty',
        ConfirmedDate date '$.ConfirmedDate', ConfirmedQty decimal(19,6) '$.ConfirmedQty') AS s;

    SELECT l.LineNumber, l.UnitPrice, l.ConfirmedUnitPrice, l.ConfirmationState INTO #OldLines FROM purch.PurchaseOrderLine AS l WHERE l.OrderId = @OrderId;
    SELECT l.LineNumber, s.Seq, s.RequestedDate, s.Qty, s.ConfirmedDate, s.ConfirmedQty INTO #OldSched
    FROM purch.PurchaseOrderSchedule AS s JOIN purch.PurchaseOrderLine AS l ON l.Id = s.LineId WHERE l.OrderId = @OrderId;

    UPDATE purch.PurchaseOrder
    SET RequestedDate = CONVERT(date, JSON_VALUE(@Header, '$.RequestedDate')), PaymentTermDays = CONVERT(smallint, JSON_VALUE(@Header, '$.PaymentTermDays')),
        AdvancePct = CONVERT(decimal(9,4), JSON_VALUE(@Header, '$.AdvancePct')), Incoterm = JSON_VALUE(@Header, '$.Incoterm'),
        IncotermPlace = JSON_VALUE(@Header, '$.IncotermPlace'), TransportModeCode = JSON_VALUE(@Header, '$.TransportModeCode'),
        SupplierEmail = NULLIF(LTRIM(RTRIM(JSON_VALUE(@Header, '$.SupplierEmail'))), N''), [Language] = JSON_VALUE(@Header, '$.Language'), NoteToSupplier = JSON_VALUE(@Header, '$.NoteToSupplier'),
        InternalNote = JSON_VALUE(@Header, '$.InternalNote'), NetAmount = CONVERT(decimal(19,4), JSON_VALUE(@Header, '$.NetAmount')),
        VatAmount = CONVERT(decimal(19,4), JSON_VALUE(@Header, '$.VatAmount')), TotalAmount = CONVERT(decimal(19,4), JSON_VALUE(@Header, '$.TotalAmount')),
        NetAmountRon = CONVERT(decimal(19,4), JSON_VALUE(@Header, '$.NetAmountRon')), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    WHERE Id = @OrderId;

    -- Liniile adaugate de o revizie refuzata dispar la refacerea versiunii anterioare.
    IF @Explicit = 1
    BEGIN
        DELETE s FROM purch.PurchaseOrderSchedule AS s JOIN purch.PurchaseOrderLine AS l ON l.Id = s.LineId
        WHERE l.OrderId = @OrderId AND NOT EXISTS (SELECT 1 FROM #New AS n WHERE n.LineNumber = l.LineNumber);
        DELETE l FROM purch.PurchaseOrderLine AS l WHERE l.OrderId = @OrderId AND NOT EXISTS (SELECT 1 FROM #New AS n WHERE n.LineNumber = l.LineNumber);
    END;

    UPDATE l
    SET ItemVariantId = n.ItemVariantId, UomId = n.UomId, Qty = n.Qty, QtyBase = n.QtyBase, UnitPrice = n.UnitPrice, DiscountPct = n.DiscountPct, PriceSource = n.PriceSource,
        PriceListLineId = n.PriceListLineId, ProposedUnitPrice = n.ProposedUnitPrice, PriceReason = n.PriceReason, VatRateId = n.VatRateId, NetAmount = n.NetAmount,
        SupplierItemCode = n.SupplierItemCode, CostCenterId = n.CostCenterId, ProjectId = n.ProjectId,
        ConfirmedUnitPrice = CASE WHEN @Explicit = 1 THEN n.ConfirmedUnitPrice WHEN @AutoConfirm = 1 THEN n.UnitPrice
                                  WHEN o.UnitPrice = n.UnitPrice OR o.ConfirmedUnitPrice = n.UnitPrice THEN o.ConfirmedUnitPrice END,
        ConfirmationState = CASE WHEN @Explicit = 1 THEN ISNULL(n.ConfirmationState, 0) WHEN @AutoConfirm = 1 THEN 1
                                 WHEN o.UnitPrice = n.UnitPrice OR o.ConfirmedUnitPrice = n.UnitPrice THEN o.ConfirmationState ELSE 0 END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    FROM purch.PurchaseOrderLine AS l
    JOIN #New AS n ON n.LineNumber = l.LineNumber
    JOIN #OldLines AS o ON o.LineNumber = l.LineNumber
    WHERE l.OrderId = @OrderId;

    INSERT INTO purch.PurchaseOrderLine (OrderId, LineNumber, ItemVariantId, UomId, Qty, QtyBase, UnitPrice, DiscountPct, PriceSource, PriceListLineId, ProposedUnitPrice,
        PriceReason, VatRateId, NetAmount, SupplierItemCode, CostCenterId, ProjectId, ConfirmedUnitPrice, ConfirmationState, CreatedBy)
    SELECT @OrderId, n.LineNumber, n.ItemVariantId, n.UomId, n.Qty, n.QtyBase, n.UnitPrice, n.DiscountPct, n.PriceSource, n.PriceListLineId, n.ProposedUnitPrice, n.PriceReason,
           n.VatRateId, n.NetAmount, n.SupplierItemCode, n.CostCenterId, n.ProjectId,
           CASE WHEN @Explicit = 1 THEN n.ConfirmedUnitPrice WHEN @AutoConfirm = 1 THEN n.UnitPrice END,
           CASE WHEN @Explicit = 1 THEN ISNULL(n.ConfirmationState, 0) WHEN @AutoConfirm = 1 THEN 1 ELSE 0 END, @ActorId
    FROM #New AS n WHERE NOT EXISTS (SELECT 1 FROM #OldLines AS o WHERE o.LineNumber = n.LineNumber);

    DELETE s FROM purch.PurchaseOrderSchedule AS s JOIN purch.PurchaseOrderLine AS l ON l.Id = s.LineId WHERE l.OrderId = @OrderId;
    INSERT INTO purch.PurchaseOrderSchedule (LineId, Seq, RequestedDate, Qty, ConfirmedDate, ConfirmedQty, CreatedBy)
    SELECT l.Id, s.Seq, s.RequestedDate, s.Qty,
           CASE WHEN @Explicit = 1 THEN s.ConfirmedDate WHEN @AutoConfirm = 1 THEN s.RequestedDate
                WHEN o.Seq IS NOT NULL AND o.RequestedDate = s.RequestedDate AND o.Qty = s.Qty THEN o.ConfirmedDate END,
           CASE WHEN @Explicit = 1 THEN s.ConfirmedQty WHEN @AutoConfirm = 1 THEN s.Qty
                WHEN o.Seq IS NOT NULL AND o.RequestedDate = s.RequestedDate AND o.Qty = s.Qty THEN o.ConfirmedQty END, @ActorId
    FROM #NewSched AS s
    JOIN purch.PurchaseOrderLine AS l ON l.OrderId = @OrderId AND l.LineNumber = s.LineNumber
    LEFT JOIN #OldSched AS o ON o.LineNumber = s.LineNumber AND o.Seq = s.Seq;
END;
