CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrder_FollowUp
    @CompanyId int,
    @Today     date
AS
BEGIN
    -- Urmarirea zilnica a comenzilor unei firme (02.04, A3 4.5), pe seturi. Alege reamintirile care trebuie sa plece azi si le inregistreaza in
    -- PurchaseOrderReminder (cel mult una de fiecare fel pe comanda si zi: o a doua rulare in aceeasi zi nu mai gaseste nimic, deci jobul e idempotent).
    -- Fel 1: comanda trimisa, cu confirmare ceruta, ramasa neconfirmata de OrderConfirmationReminderDays zile lucratoare. Fel 2: o livrare cu data asteptata
    -- depasita de cel putin OverdueReminderDays zile si cu rest de primit. Seturile: 1 reamintirile (comanda, fel, furnizor, adresa, AutoEmailSupplier, achizitor,
    -- cea mai veche data asteptata cu rest), 2 liniile intarziate (fel 2) cu restul in UM a liniei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @ConfDays tinyint = 2, @LateDays tinyint = 1;
    SELECT @ConfDays = OrderConfirmationReminderDays, @LateDays = OverdueReminderDays FROM purch.PurchaseSettings WHERE CompanyId = @CompanyId;

    CREATE TABLE #Late (OrderId bigint NOT NULL, LineId bigint NOT NULL, LineNumber smallint NOT NULL, VariantCode nvarchar(50) NOT NULL, VariantName nvarchar(250) NOT NULL,
        UomCode nvarchar(20) NOT NULL, RestQty decimal(19,6) NOT NULL, ExpectedDate date NOT NULL);
    INSERT INTO #Late
    SELECT o.Id, l.Id, l.LineNumber, v.Code, CASE WHEN it.Name = v.Name THEN v.Name ELSE it.Name + N' · ' + v.Name END, u.Code,
           (l.QtyBase - x.Received - x.Closed) * l.Qty / l.QtyBase,
           (SELECT MIN(s.ExpectedDate) FROM purch.PurchaseOrderSchedule AS s WHERE s.LineId = l.Id AND s.IsOpen = 1 AND s.ExpectedDate <= DATEADD(DAY, -@LateDays, @Today))
    FROM purch.PurchaseOrder AS o
    JOIN purch.PurchaseOrderLine AS l ON l.OrderId = o.Id AND l.IsClosed = 0
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    JOIN core.Item AS it ON it.Id = v.ItemId
    JOIN core.UnitOfMeasure AS u ON u.Id = l.UomId
    CROSS APPLY (SELECT ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d WHERE d.SourceDocumentType = 'Purchasing.PurchaseOrder' AND d.SourceLineId = l.Id
                                  AND d.ConsumptionGroup = 'RECEIVE' AND d.State = 2), 0) AS Received,
                        ISNULL((SELECT c.ClosedQty FROM core.DocumentLineClosure AS c WHERE c.SourceDocumentType = 'Purchasing.PurchaseOrder' AND c.SourceLineId = l.Id
                                  AND c.ConsumptionGroup = 'RECEIVE' AND c.ReopenedAt IS NULL), 0) AS Closed) AS x
    WHERE o.CompanyId = @CompanyId AND o.[Status] IN (3, 6) AND l.QtyBase > x.Received + x.Closed
      AND EXISTS (SELECT 1 FROM purch.PurchaseOrderSchedule AS s WHERE s.LineId = l.Id AND s.IsOpen = 1 AND s.ExpectedDate <= DATEADD(DAY, -@LateDays, @Today));

    CREATE TABLE #Due (OrderId bigint NOT NULL, Kind tinyint NOT NULL, ExpectedDate date NULL, PRIMARY KEY (OrderId, Kind));
    INSERT INTO #Due (OrderId, Kind, ExpectedDate)
    SELECT o.Id, 1, NULL FROM purch.PurchaseOrder AS o
    WHERE o.CompanyId = @CompanyId AND o.[Status] = 6 AND o.ConfirmationRequired = 1 AND o.SentAt IS NOT NULL
      AND purch.fn_BusinessDays(CONVERT(date, o.SentAt), @Today) >= @ConfDays
    UNION ALL
    SELECT OrderId, 2, MIN(ExpectedDate) FROM #Late GROUP BY OrderId;

    DECLARE @New TABLE (OrderId bigint NOT NULL, Kind tinyint NOT NULL);
    INSERT INTO purch.PurchaseOrderReminder (CompanyId, OrderId, Kind, ReminderDate, SentToSupplier)
    OUTPUT inserted.OrderId, inserted.Kind INTO @New (OrderId, Kind)
    SELECT @CompanyId, d.OrderId, d.Kind, @Today, CASE WHEN ISNULL(t.AutoEmailSupplier, 1) = 1 AND NULLIF(ISNULL(o.SupplierEmail, t.OrderEmail), N'') IS NOT NULL THEN 1 ELSE 0 END
    FROM #Due AS d
    JOIN purch.PurchaseOrder AS o ON o.Id = d.OrderId
    LEFT JOIN purch.SupplierTerms AS t ON t.CompanyId = o.CompanyId AND t.PartnerId = o.PartnerId
    WHERE NOT EXISTS (SELECT 1 FROM purch.PurchaseOrderReminder AS r WHERE r.OrderId = d.OrderId AND r.Kind = d.Kind AND r.ReminderDate = @Today);

    SELECT o.Id AS OrderId, o.Number, n.Kind, o.PartnerId, p.Name AS PartnerName, ISNULL(o.SupplierEmail, t.OrderEmail) AS SupplierEmail,
           CAST(ISNULL(t.AutoEmailSupplier, 1) AS bit) AS AutoEmailSupplier, o.BuyerUserId, d.ExpectedDate, o.SentAt
    FROM @New AS n
    JOIN #Due AS d ON d.OrderId = n.OrderId AND d.Kind = n.Kind
    JOIN purch.PurchaseOrder AS o ON o.Id = n.OrderId
    JOIN core.Partner AS p ON p.Id = o.PartnerId
    LEFT JOIN purch.SupplierTerms AS t ON t.CompanyId = o.CompanyId AND t.PartnerId = o.PartnerId
    ORDER BY o.Id, n.Kind;

    SELECT l.OrderId, l.LineNumber, l.VariantCode, l.VariantName, l.UomCode, l.RestQty, l.ExpectedDate
    FROM #Late AS l JOIN @New AS n ON n.OrderId = l.OrderId AND n.Kind = 2 ORDER BY l.OrderId, l.LineNumber;
END;
