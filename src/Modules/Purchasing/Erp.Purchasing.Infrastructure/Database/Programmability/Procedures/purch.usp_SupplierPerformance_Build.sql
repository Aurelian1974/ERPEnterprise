CREATE OR ALTER PROCEDURE purch.usp_SupplierPerformance_Build
    @CompanyId int,
    @Month     date,
    @Today     date,
    @Force     bit = 0
AS
BEGIN
    -- Instantaneul lunar al performantei (02.04 A7 3.2, 4.1), pe seturi: numaratorii si numitorii pe furnizor, din livrarile programate (A3), NIR-uri si diferente (A4),
    -- facturi si potrivire (A5), cereri de oferta (A2) si confirmari (A3). Luna inghetata nu se recalculeaza (53801 la o recalculare ceruta explicit). O livrare
    -- scadenta intr-o luna inghetata si primita in luna data intra aici, ca livrare tarzie. Scorul si clasa le calculeaza aplicatia (SetScores).
    -- Datele documentelor (scadenta, NIR, factura) sunt zile ale Romaniei; momentele trimiterii si confirmarii (SentAt, ConfirmedAt) sunt UTC. Luna se
    -- compara cu momentele UTC prin capetele ei convertite din ora Romaniei (GTB Standard Time = Europe/Bucharest, cu ora de vara), iar termenul de livrare
    -- numara zilele de la ziua Romaniei a trimiterii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @From date = DATEFROMPARTS(YEAR(@Month), MONTH(@Month), 1);
    DECLARE @To date = EOMONTH(@From);
    DECLARE @Through date = CASE WHEN @Today < @To THEN @Today ELSE @To END;
    DECLARE @FromUtc datetime2(3) = CAST(CAST(@From AS datetime2(3)) AT TIME ZONE N'GTB Standard Time' AT TIME ZONE N'UTC' AS datetime2(3));
    DECLARE @EndUtc datetime2(3) = CAST(CAST(DATEADD(day, 1, @Through) AS datetime2(3)) AT TIME ZONE N'GTB Standard Time' AT TIME ZONE N'UTC' AS datetime2(3));
    IF EXISTS (SELECT 1 FROM purch.SupplierPerformanceMonth WHERE CompanyId = @CompanyId AND [Month] = @From AND IsFrozen = 1)
    BEGIN
        IF @Force = 1
            THROW 53801, N'Luna este închisă; performanța ei nu se mai recalculează.', 1;
        RETURN;
    END;

    DECLARE @Early int, @Late int, @Tol decimal(9,4);
    SELECT @Early = ISNULL(MAX(OtdEarlyDays), 2), @Late = ISNULL(MAX(OtdLateDays), 0), @Tol = ISNULL(MAX(CompleteTolerancePct), 2)
    FROM purch.PurchaseSettings WHERE CompanyId = @CompanyId;

    -- Receptiile pe linia de comanda (legaturile RECEIVE active, NIR validat), cumulate in timp.
    WITH Rec AS (
        SELECT k.SourceLineId AS OrderLineId, g.ReceiptDate, SUM(k.Qty) AS Qty
        FROM core.DocumentLink AS k
        JOIN purch.GoodsReceipt AS g ON g.Id = k.DestDocumentId AND g.[Status] = 3 AND g.IsReversal = 0 AND g.CompanyId = @CompanyId
        WHERE k.SourceDocumentType = 'Purchasing.PurchaseOrder' AND k.ConsumptionGroup = 'RECEIVE' AND k.State = 2 AND k.DestDocumentType = 'Purchasing.GoodsReceipt'
          AND g.ReceiptDate <= @Through
        GROUP BY k.SourceLineId, g.ReceiptDate
    ), RecCum AS (
        SELECT OrderLineId, ReceiptDate, SUM(Qty) OVER (PARTITION BY OrderLineId ORDER BY ReceiptDate ROWS UNBOUNDED PRECEDING) AS Cum
        FROM Rec
    ), Sched AS (
        SELECT o.PartnerId, s.Id AS ScheduleId, l.Id AS OrderLineId, s.ExpectedDate, l.ClosedRestFault,
               SUM(ISNULL(s.ConfirmedQty, s.Qty)) OVER (PARTITION BY l.Id ORDER BY s.ExpectedDate, s.Seq ROWS UNBOUNDED PRECEDING)
                   * CASE WHEN l.Qty = 0 THEN 1 ELSE l.QtyBase / l.Qty END AS CumQty,
               (SUM(ISNULL(s.ConfirmedQty, s.Qty)) OVER (PARTITION BY l.Id ORDER BY s.ExpectedDate, s.Seq ROWS UNBOUNDED PRECEDING) - ISNULL(s.ConfirmedQty, s.Qty))
                   * CASE WHEN l.Qty = 0 THEN 1 ELSE l.QtyBase / l.Qty END AS PrevCum
        FROM purch.PurchaseOrderSchedule AS s
        JOIN purch.PurchaseOrderLine AS l ON l.Id = s.LineId
        JOIN purch.PurchaseOrder AS o ON o.Id = l.OrderId AND o.CompanyId = @CompanyId AND o.[Status] IN (3, 4, 5, 6)
    ), Dlv AS (
        SELECT sc.PartnerId, sc.ExpectedDate, sc.ClosedRestFault,
               (SELECT MIN(r.ReceiptDate) FROM RecCum AS r WHERE r.OrderLineId = sc.OrderLineId AND r.Cum > sc.PrevCum) AS FirstDate,
               (SELECT MIN(r.ReceiptDate) FROM RecCum AS r WHERE r.OrderLineId = sc.OrderLineId AND r.Cum >= sc.CumQty * (1 - @Tol / 100)) AS FullDate
        FROM Sched AS sc
    ), Counted AS (
        -- Livrarile scadente in luna; plus cele scadente intr-o luna inghetata si primite in luna aceasta (tarzii).
        SELECT d.PartnerId,
               CASE WHEN d.ExpectedDate BETWEEN @From AND @To THEN 0 ELSE 1 END AS IsLate,
               CASE WHEN d.ExpectedDate BETWEEN @From AND @To AND d.FirstDate BETWEEN DATEADD(day, -@Early, d.ExpectedDate) AND DATEADD(day, @Late, d.ExpectedDate) THEN 1 ELSE 0 END AS OnTime,
               CASE WHEN d.FullDate IS NOT NULL THEN 1 ELSE 0 END AS InFull,
               CASE WHEN d.ExpectedDate BETWEEN @From AND @To AND d.FullDate BETWEEN DATEADD(day, -@Early, d.ExpectedDate) AND DATEADD(day, @Late, d.ExpectedDate) THEN 1 ELSE 0 END AS Otif
        FROM Dlv AS d
        -- Livrarea neprimita deloc, din restul inchis la cererea noastra (A7 3.8), nu intra; cea inchisa din vina furnizorului ramane, ca nelivrata.
        WHERE NOT (ISNULL(d.ClosedRestFault, 0) = 2 AND d.FirstDate IS NULL)
          AND ((d.ExpectedDate BETWEEN @From AND @To AND d.ExpectedDate <= @Through)
           OR (d.ExpectedDate < @From AND d.FirstDate BETWEEN @From AND @Through
               AND EXISTS (SELECT 1 FROM purch.SupplierPerformanceMonth AS f WHERE f.CompanyId = @CompanyId AND f.PartnerId = d.PartnerId
                           AND f.[Month] = DATEFROMPARTS(YEAR(d.ExpectedDate), MONTH(d.ExpectedDate), 1) AND f.IsFrozen = 1)))
    )
    SELECT PartnerId, COUNT(*) AS Deliveries, SUM(OnTime) AS OnTimeDeliveries, SUM(InFull) AS InFullDeliveries, SUM(Otif) AS OtifDeliveries
    INTO #D FROM Counted GROUP BY PartnerId;

    SELECT g.PartnerId, SUM((gl.AcceptedQty + gl.RefusedQty) * gl.UomFactor) AS ReceivedQtyBase,
           SUM(gl.RefusedQty * gl.UomFactor) + ISNULL(SUM(sh.Qty * gl.UomFactor), 0) AS IssueQtyBase
    INTO #Q
    FROM purch.GoodsReceipt AS g JOIN purch.GoodsReceiptLine AS gl ON gl.ReceiptId = g.Id
    OUTER APPLY (SELECT SUM(x.Qty) AS Qty FROM purch.GoodsReceiptDiscrepancy AS x WHERE x.LineId = gl.Id AND x.Kind = 1) AS sh
    WHERE g.CompanyId = @CompanyId AND g.[Status] = 3 AND g.IsReversal = 0 AND g.ReceiptDate BETWEEN @From AND @Through
    GROUP BY g.PartnerId;

    SELECT g.PartnerId, COUNT(*) AS Reports
    INTO #R
    FROM purch.ReceiptReport AS r JOIN purch.GoodsReceipt AS g ON g.Id = r.ReceiptId
    WHERE r.CompanyId = @CompanyId AND r.ReportDate BETWEEN @From AND @Through
    GROUP BY g.PartnerId;

    SELECT i.PartnerId, SUM(i.NetAmountRon) AS InvoicedNetRon,
           ISNULL(SUM(dev.Amount), 0) AS PriceDeviationRon,
           SUM(CASE WHEN i.MatchStatus <> 0 THEN 1 ELSE 0 END) AS InvoicesWithOrder,
           SUM(CASE WHEN i.MatchStatus IN (1, 2) THEN 1 ELSE 0 END) AS InvoicesMatched
    INTO #I
    FROM purch.SupplierInvoice AS i
    OUTER APPLY (SELECT SUM(m.PriceDiffAmountRon) AS Amount FROM purch.SupplierInvoiceMatch AS m JOIN purch.SupplierInvoiceLine AS il ON il.Id = m.LineId
                 WHERE il.InvoiceId = i.Id AND m.PriceDiffAmountRon > 0) AS dev
    WHERE i.CompanyId = @CompanyId AND i.[Status] = 3 AND i.DocKind = 1 AND i.IsInternalReversal = 0 AND i.DocumentDate BETWEEN @From AND @Through
    GROUP BY i.PartnerId;

    SELECT s.PartnerId, COUNT(*) AS RfqSent, SUM(CASE WHEN s.[Status] = 3 THEN 1 ELSE 0 END) AS RfqAnswered
    INTO #F
    FROM purch.RfqSupplier AS s JOIN purch.Rfq AS r ON r.Id = s.RfqId AND r.CompanyId = @CompanyId
    WHERE s.SentAt >= @FromUtc AND s.SentAt < @EndUtc
    GROUP BY s.PartnerId;

    SELECT o.PartnerId, SUM(DATEDIFF(minute, o.SentAt, o.ConfirmedAt) / 1440.0) AS ConfirmDaysSum, COUNT(*) AS Confirmations
    INTO #C
    FROM purch.PurchaseOrder AS o
    WHERE o.CompanyId = @CompanyId AND o.SentAt IS NOT NULL AND o.ConfirmedAt >= @FromUtc AND o.ConfirmedAt < @EndUtc
    GROUP BY o.PartnerId;

    SELECT g.PartnerId, SUM(DATEDIFF(day, CAST(o.SentAt AT TIME ZONE N'UTC' AT TIME ZONE N'GTB Standard Time' AS date), g.ReceiptDate) * gl.NetAmountRon) AS LeadTimeDaysWeighted, SUM(gl.NetAmountRon) AS LeadTimeValueRon
    INTO #L
    FROM purch.GoodsReceipt AS g JOIN purch.GoodsReceiptLine AS gl ON gl.ReceiptId = g.Id
    CROSS APPLY (SELECT TOP (1) po.SentAt FROM core.DocumentLink AS k JOIN purch.PurchaseOrderLine AS pl ON pl.Id = k.SourceLineId JOIN purch.PurchaseOrder AS po ON po.Id = pl.OrderId
                 WHERE k.DestDocumentType = 'Purchasing.GoodsReceipt' AND k.DestLineId = gl.Id AND k.SourceDocumentType = 'Purchasing.PurchaseOrder'
                   AND k.ConsumptionGroup = 'RECEIVE' AND k.State = 2 AND po.SentAt IS NOT NULL) AS o
    WHERE g.CompanyId = @CompanyId AND g.[Status] = 3 AND g.IsReversal = 0 AND g.ReceiptDate BETWEEN @From AND @Through AND gl.NetAmountRon > 0
    GROUP BY g.PartnerId;

    -- Loturile respinse din carantina si retragerile cu sursa furnizorul, notate din evenimentele Stocurilor (A7 5.2), pe ziua Romaniei a evenimentului.
    SELECT e.PartnerId, SUM(CASE WHEN e.Kind = 1 THEN 1 ELSE 0 END) AS RejectedLots, SUM(CASE WHEN e.Kind = 2 THEN 1 ELSE 0 END) AS Recalls
    INTO #E
    FROM purch.SupplierQualityEvent AS e
    WHERE e.CompanyId = @CompanyId AND e.EventDate BETWEEN @From AND @Through
    GROUP BY e.PartnerId;

    DECLARE @P TABLE (PartnerId int PRIMARY KEY);
    INSERT INTO @P SELECT PartnerId FROM #D UNION SELECT PartnerId FROM #Q UNION SELECT PartnerId FROM #I UNION SELECT PartnerId FROM #F UNION SELECT PartnerId FROM #C
        UNION SELECT PartnerId FROM #L UNION SELECT PartnerId FROM #R UNION SELECT PartnerId FROM #E
        UNION SELECT PartnerId FROM purch.SupplierPerformanceMonth WHERE CompanyId = @CompanyId AND [Month] = @From;

    MERGE purch.SupplierPerformanceMonth AS target
    USING (
        SELECT p.PartnerId, ISNULL(d.Deliveries, 0) AS Deliveries, ISNULL(d.OnTimeDeliveries, 0) AS OnTimeDeliveries, ISNULL(d.InFullDeliveries, 0) AS InFullDeliveries,
               ISNULL(d.OtifDeliveries, 0) AS OtifDeliveries, ISNULL(q.ReceivedQtyBase, 0) AS ReceivedQtyBase, ISNULL(q.IssueQtyBase, 0) AS IssueQtyBase,
               ISNULL(r.Reports, 0) AS DiscrepancyReports, ISNULL(e.RejectedLots, 0) AS RejectedLots, ISNULL(e.Recalls, 0) AS Recalls, ISNULL(i.InvoicedNetRon, 0) AS InvoicedNetRon, ISNULL(i.PriceDeviationRon, 0) AS PriceDeviationRon,
               ISNULL(i.InvoicesWithOrder, 0) AS InvoicesWithOrder, ISNULL(i.InvoicesMatched, 0) AS InvoicesMatched, ISNULL(f.RfqSent, 0) AS RfqSent,
               ISNULL(f.RfqAnswered, 0) AS RfqAnswered, ISNULL(c.ConfirmDaysSum, 0) AS ConfirmDaysSum, ISNULL(c.Confirmations, 0) AS Confirmations,
               ISNULL(l.LeadTimeDaysWeighted, 0) AS LeadTimeDaysWeighted, ISNULL(l.LeadTimeValueRon, 0) AS LeadTimeValueRon
        FROM @P AS p
        LEFT JOIN #D AS d ON d.PartnerId = p.PartnerId LEFT JOIN #Q AS q ON q.PartnerId = p.PartnerId LEFT JOIN #R AS r ON r.PartnerId = p.PartnerId
        LEFT JOIN #I AS i ON i.PartnerId = p.PartnerId LEFT JOIN #F AS f ON f.PartnerId = p.PartnerId LEFT JOIN #C AS c ON c.PartnerId = p.PartnerId
        LEFT JOIN #L AS l ON l.PartnerId = p.PartnerId LEFT JOIN #E AS e ON e.PartnerId = p.PartnerId
    ) AS source
    ON target.CompanyId = @CompanyId AND target.PartnerId = source.PartnerId AND target.[Month] = @From
    WHEN MATCHED AND target.IsFrozen = 0 THEN UPDATE SET
        Deliveries = source.Deliveries, OnTimeDeliveries = source.OnTimeDeliveries, InFullDeliveries = source.InFullDeliveries, OtifDeliveries = source.OtifDeliveries,
        ReceivedQtyBase = source.ReceivedQtyBase, IssueQtyBase = source.IssueQtyBase, DiscrepancyReports = source.DiscrepancyReports, RejectedLots = source.RejectedLots,
        Recalls = source.Recalls, InvoicedNetRon = source.InvoicedNetRon,
        PriceDeviationRon = source.PriceDeviationRon, InvoicesWithOrder = source.InvoicesWithOrder, InvoicesMatched = source.InvoicesMatched, RfqSent = source.RfqSent,
        RfqAnswered = source.RfqAnswered, ConfirmDaysSum = source.ConfirmDaysSum, Confirmations = source.Confirmations, LeadTimeDaysWeighted = source.LeadTimeDaysWeighted,
        LeadTimeValueRon = source.LeadTimeValueRon, CalculatedAt = SYSUTCDATETIME()
    WHEN NOT MATCHED BY TARGET THEN INSERT (CompanyId, PartnerId, [Month], Deliveries, OnTimeDeliveries, InFullDeliveries, OtifDeliveries, ReceivedQtyBase, IssueQtyBase,
        DiscrepancyReports, RejectedLots, Recalls, InvoicedNetRon, PriceDeviationRon, InvoicesWithOrder, InvoicesMatched, RfqSent, RfqAnswered, ConfirmDaysSum, Confirmations,
        LeadTimeDaysWeighted, LeadTimeValueRon, Score, Class, CalculatedAt)
    VALUES (@CompanyId, source.PartnerId, @From, source.Deliveries, source.OnTimeDeliveries, source.InFullDeliveries, source.OtifDeliveries, source.ReceivedQtyBase,
        source.IssueQtyBase, source.DiscrepancyReports, source.RejectedLots, source.Recalls, source.InvoicedNetRon, source.PriceDeviationRon, source.InvoicesWithOrder, source.InvoicesMatched, source.RfqSent,
        source.RfqAnswered, source.ConfirmDaysSum, source.Confirmations, source.LeadTimeDaysWeighted, source.LeadTimeValueRon, NULL, 9, SYSUTCDATETIME());

    SELECT PartnerId FROM purch.SupplierPerformanceMonth WHERE CompanyId = @CompanyId AND [Month] = @From AND IsFrozen = 0;
END;
GO
