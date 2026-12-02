CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrder_Confirm
    @CompanyId   int,
    @Id          bigint,
    @SupplierRef nvarchar(100) = NULL,
    @Source      tinyint = 1,
    @Lines       nvarchar(max),
    @ActorId     int
AS
BEGIN
    -- Inregistreaza confirmarea furnizorului (02.04, A3 4.4). @Lines = tablou JSON {LineId, ConfirmedUnitPrice, PriceDecision, Schedules: [{ScheduleId,
    -- ConfirmedQty, ConfirmedDate, QtyDecision, BacklogDate, DateDecision}]}; deciziile: pret 1 acceptat, 2 contestat; cantitate 1 restul se inchide, 2 restul
    -- ramane restanta pe o livrare noua (cu data furnizorului sau neconfirmata); data 1 acceptata, 2 contestata (livrarea ramane neconfirmata). O diferenta
    -- (cantitate mai mica, data mai tarzie, pret peste toleranta) fara decizie refuza salvarea (53211) si nu scrie nimic. Pretul in toleranta
    -- (PriceVarianceTolerancePct sau PriceVarianceToleranceAmount) se accepta direct. Cantitate negativa sau peste cea comandata, data inaintea comenzii: 53208;
    -- comanda nu e Trimisa sau Confirmata: 53201; linie sau livrare straina: 53015; lipseste: 53017. Jurnalul PurchaseOrderConfirmation e doar adaugare.
    -- Seturile intoarse: 1 comanda; 2 pe linie restul de inchis (in UM de baza) si pretul acceptat peste toleranta (de aplicat printr-o revizie); 3 pe livrare
    -- ce s-a confirmat, pentru eveniment.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @DocDate date, @PartnerId int;
    SELECT @Status = [Status], @DocDate = DocDate, @PartnerId = PartnerId FROM purch.PurchaseOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 53017, N'Comanda nu există.', 1;
    IF @Status NOT IN (3, 6)
        THROW 53201, N'Se confirmă doar o comandă trimisă sau confirmată.', 1;

    CREATE TABLE #In (LineId bigint NOT NULL PRIMARY KEY, ConfirmedUnitPrice decimal(19,6) NULL, PriceDecision tinyint NULL, Schedules nvarchar(max) NULL);
    INSERT INTO #In SELECT LineId, ConfirmedUnitPrice, PriceDecision, Schedules
    FROM OPENJSON(ISNULL(@Lines, N'[]')) WITH (LineId bigint '$.LineId', ConfirmedUnitPrice decimal(19,6) '$.ConfirmedUnitPrice', PriceDecision tinyint '$.PriceDecision',
        Schedules nvarchar(max) '$.Schedules' AS JSON);
    CREATE TABLE #InS (ScheduleId bigint NOT NULL PRIMARY KEY, LineId bigint NOT NULL, ConfirmedQty decimal(19,6) NULL, ConfirmedDate date NULL, QtyDecision tinyint NULL,
        BacklogDate date NULL, DateDecision tinyint NULL);
    INSERT INTO #InS SELECT s.ScheduleId, i.LineId, s.ConfirmedQty, s.ConfirmedDate, s.QtyDecision, s.BacklogDate, s.DateDecision
    FROM #In AS i CROSS APPLY OPENJSON(i.Schedules) WITH (ScheduleId bigint '$.ScheduleId', ConfirmedQty decimal(19,6) '$.ConfirmedQty', ConfirmedDate date '$.ConfirmedDate',
        QtyDecision tinyint '$.QtyDecision', BacklogDate date '$.BacklogDate', DateDecision tinyint '$.DateDecision') AS s;

    IF NOT EXISTS (SELECT 1 FROM #In)
        THROW 53016, N'Confirmarea nu are nicio linie.', 1;
    IF EXISTS (SELECT 1 FROM #In AS i WHERE NOT EXISTS (SELECT 1 FROM purch.PurchaseOrderLine AS l WHERE l.Id = i.LineId AND l.OrderId = @Id AND l.IsClosed = 0))
       OR EXISTS (SELECT 1 FROM #InS AS s WHERE NOT EXISTS (SELECT 1 FROM purch.PurchaseOrderSchedule AS x WHERE x.Id = s.ScheduleId AND x.LineId = s.LineId))
        THROW 53015, N'O linie sau o livrare a confirmării nu aparține comenzii sau linia e închisă.', 1;
    IF EXISTS (SELECT 1 FROM #InS AS s JOIN purch.PurchaseOrderSchedule AS x ON x.Id = s.ScheduleId
               WHERE s.ConfirmedQty < 0 OR s.ConfirmedQty > x.Qty OR s.ConfirmedDate < @DocDate OR (s.ConfirmedQty IS NULL AND s.ConfirmedDate IS NULL))
        THROW 53208, N'O livrare are cantitate confirmată negativă sau peste cea comandată, ori dată confirmată înaintea datei comenzii.', 1;

    DECLARE @TolPct decimal(9,4), @TolAmount decimal(19,4);
    SELECT @TolPct = ISNULL(PriceVarianceTolerancePct, 0), @TolAmount = ISNULL(PriceVarianceToleranceAmount, 0) FROM purch.PurchaseSettings WHERE CompanyId = @CompanyId;
    SELECT @TolPct = ISNULL(@TolPct, 0), @TolAmount = ISNULL(@TolAmount, 0);

    -- Diferentele de decis (53211): nimic nu se scrie pana nu sunt toate decise.
    IF EXISTS (SELECT 1 FROM #InS AS s JOIN purch.PurchaseOrderSchedule AS x ON x.Id = s.ScheduleId
               WHERE (s.ConfirmedQty < x.Qty AND s.QtyDecision IS NULL) OR (s.ConfirmedDate > x.RequestedDate AND s.DateDecision IS NULL)
                  OR (s.QtyDecision IS NOT NULL AND s.QtyDecision NOT IN (1, 2)) OR (s.DateDecision IS NOT NULL AND s.DateDecision NOT IN (1, 2)))
       OR EXISTS (SELECT 1 FROM #In AS i JOIN purch.PurchaseOrderLine AS l ON l.Id = i.LineId
                  WHERE i.ConfirmedUnitPrice IS NOT NULL AND i.ConfirmedUnitPrice <> l.UnitPrice AND i.PriceDecision IS NULL
                    AND ABS(i.ConfirmedUnitPrice - l.UnitPrice) * 100.0 > @TolPct * NULLIF(l.UnitPrice, 0)
                    AND ABS(i.ConfirmedUnitPrice - l.UnitPrice) * l.Qty > @TolAmount)
        THROW 53211, N'Diferențele din confirmare trebuie decise înainte de salvare.', 1;

    -- Reperele inainte de modificare (cantitatea si data ceruta), pentru jurnal si pentru restanta.
    CREATE TABLE #Work (ScheduleId bigint NOT NULL PRIMARY KEY, LineId bigint NOT NULL, Seq smallint NOT NULL, OrigQty decimal(19,6) NOT NULL, RequestedDate date NOT NULL,
        ConfirmedQty decimal(19,6) NULL, ConfirmedDate date NULL, QtyDecision tinyint NULL, BacklogDate date NULL, DateDecision tinyint NULL, Contested bit NOT NULL,
        QtyChanged bit NOT NULL, DateChanged bit NOT NULL);
    INSERT INTO #Work
    SELECT x.Id, x.LineId, x.Seq, x.Qty, x.RequestedDate, s.ConfirmedQty, s.ConfirmedDate, s.QtyDecision, s.BacklogDate, s.DateDecision,
           CASE WHEN s.DateDecision = 2 THEN 1 ELSE 0 END,
           CASE WHEN ISNULL(s.ConfirmedQty, x.Qty) < x.Qty THEN 1 ELSE 0 END,
           CASE WHEN s.ConfirmedDate > x.RequestedDate THEN 1 ELSE 0 END
    FROM #InS AS s JOIN purch.PurchaseOrderSchedule AS x ON x.Id = s.ScheduleId;

    -- Jurnalul, pe livrare, cu decizia care a primit-o (contestata daca data a fost contestata).
    INSERT INTO purch.PurchaseOrderConfirmation (OrderId, LineId, ScheduleId, ConfirmedQty, ConfirmedUnitPrice, ConfirmedDate, Source, SupplierRef, RecordedBy, Decision, DecisionReason)
    SELECT @Id, w.LineId, w.ScheduleId, w.ConfirmedQty, i.ConfirmedUnitPrice, w.ConfirmedDate, @Source, NULLIF(LTRIM(RTRIM(@SupplierRef)), N''), @ActorId,
           CASE WHEN w.Contested = 1 THEN 2 ELSE 1 END,
           CASE WHEN w.Contested = 1 THEN N'Data confirmată contestată' WHEN w.QtyChanged = 1 THEN CASE w.QtyDecision WHEN 1 THEN N'Restul se închide' ELSE N'Restul rămâne restanță' END END
    FROM #Work AS w JOIN #In AS i ON i.LineId = w.LineId;
    -- Linii fara livrari trimise (doar pretul confirmat): un rand pe linie.
    INSERT INTO purch.PurchaseOrderConfirmation (OrderId, LineId, ConfirmedUnitPrice, Source, SupplierRef, RecordedBy, Decision)
    SELECT @Id, i.LineId, i.ConfirmedUnitPrice, @Source, NULLIF(LTRIM(RTRIM(@SupplierRef)), N''), @ActorId, CASE WHEN i.PriceDecision = 2 THEN 2 ELSE 1 END
    FROM #In AS i WHERE NOT EXISTS (SELECT 1 FROM #Work AS w WHERE w.LineId = i.LineId);

    -- Livrarile: confirmare (sau lasate neconfirmate daca data a fost contestata) si restanta pe livrare noua.
    UPDATE x
    SET ConfirmedQty = CASE WHEN w.Contested = 1 THEN NULL ELSE ISNULL(w.ConfirmedQty, x.Qty) END,
        ConfirmedDate = CASE WHEN w.Contested = 1 THEN NULL ELSE ISNULL(w.ConfirmedDate, ISNULL(x.ConfirmedDate, x.RequestedDate)) END,
        Qty = CASE WHEN w.QtyChanged = 1 AND w.QtyDecision = 2 AND ISNULL(w.ConfirmedQty, 0) > 0 THEN w.ConfirmedQty ELSE x.Qty END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    FROM purch.PurchaseOrderSchedule AS x JOIN #Work AS w ON w.ScheduleId = x.Id;

    INSERT INTO purch.PurchaseOrderSchedule (LineId, Seq, RequestedDate, Qty, ConfirmedDate, ConfirmedQty, CreatedBy)
    SELECT w.LineId, (SELECT MAX(Seq) FROM purch.PurchaseOrderSchedule WHERE LineId = w.LineId) + ROW_NUMBER() OVER (PARTITION BY w.LineId ORDER BY w.Seq),
           w.RequestedDate, w.OrigQty - w.ConfirmedQty, w.BacklogDate, CASE WHEN w.BacklogDate IS NOT NULL THEN w.OrigQty - w.ConfirmedQty END, @ActorId
    FROM #Work AS w WHERE w.QtyChanged = 1 AND w.QtyDecision = 2 AND ISNULL(w.ConfirmedQty, 0) > 0;

    -- Starea liniei: 1 conforma, 2 diferente acceptate, 3 diferente contestate; pretul confirmat se retine daca a fost acceptat.
    UPDATE l
    SET ConfirmedUnitPrice = CASE WHEN i.ConfirmedUnitPrice IS NULL THEN ISNULL(l.ConfirmedUnitPrice, l.UnitPrice)
                                  WHEN i.PriceDecision = 2 THEN l.ConfirmedUnitPrice ELSE i.ConfirmedUnitPrice END,
        ConfirmationState = CASE WHEN EXISTS (SELECT 1 FROM #Work AS w WHERE w.LineId = l.Id AND w.Contested = 1) OR i.PriceDecision = 2 THEN 3
                                 WHEN EXISTS (SELECT 1 FROM #Work AS w WHERE w.LineId = l.Id AND (w.QtyChanged = 1 OR w.DateChanged = 1))
                                      OR (i.ConfirmedUnitPrice IS NOT NULL AND i.ConfirmedUnitPrice <> l.UnitPrice) THEN 2 ELSE 1 END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    FROM purch.PurchaseOrderLine AS l JOIN #In AS i ON i.LineId = l.Id;

    UPDATE purch.PurchaseOrder
    SET [Status] = 3, SupplierConfirmationRef = ISNULL(NULLIF(LTRIM(RTRIM(@SupplierRef)), N''), SupplierConfirmationRef), ConfirmedAt = SYSUTCDATETIME(),
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    WHERE Id = @Id;
    IF @Status = 6
        EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.PurchaseOrder', @DocumentId = @Id,
            @FromStatus = 6, @ToStatus = 3, @Reason = N'Confirmarea furnizorului', @UserId = @ActorId;

    SELECT Id, Number, [Status], Revision, PartnerId, RowVersion FROM purch.PurchaseOrder WHERE Id = @Id;

    -- Restul de inchis pe linie (UM de baza) si pretul acceptat peste toleranta, de aplicat prin revizie.
    SELECT l.Id AS LineId,
           ISNULL((SELECT SUM(w.OrigQty - w.ConfirmedQty) FROM #Work AS w WHERE w.LineId = l.Id AND w.QtyChanged = 1 AND w.QtyDecision = 1), 0) * l.QtyBase / l.Qty AS CloseRestBase,
           CASE WHEN i.PriceDecision = 1 AND i.ConfirmedUnitPrice IS NOT NULL AND i.ConfirmedUnitPrice <> l.UnitPrice
                     AND ABS(i.ConfirmedUnitPrice - l.UnitPrice) * 100.0 > @TolPct * NULLIF(l.UnitPrice, 0)
                     AND ABS(i.ConfirmedUnitPrice - l.UnitPrice) * l.Qty > @TolAmount THEN i.ConfirmedUnitPrice END AS RevisePrice
    FROM #In AS i JOIN purch.PurchaseOrderLine AS l ON l.Id = i.LineId;

    SELECT l.ItemVariantId, l.UomId, w.LineId, w.ScheduleId, w.OrigQty AS OrderedQty, x.ConfirmedQty, x.ConfirmedDate, w.RequestedDate,
           CAST(CASE WHEN w.QtyChanged = 1 OR w.DateChanged = 1 THEN 1 ELSE 0 END AS bit) AS HasDifference
    FROM #Work AS w JOIN purch.PurchaseOrderSchedule AS x ON x.Id = w.ScheduleId JOIN purch.PurchaseOrderLine AS l ON l.Id = w.LineId;
END;
