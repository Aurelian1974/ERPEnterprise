CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrder_List
    @CompanyId   int,
    @View        tinyint = 7,
    @PartnerId   int = NULL,
    @BuyerUserId int = NULL,
    @Today       date,
    @Top         int = 500
AS
BEGIN
    -- Lista comenzilor cu vederile din A3 4.5 (SP-11): 1 De aprobat, 2 De trimis, 3 Neconfirmate, 4 De primit saptamana aceasta, 5 Intarziate,
    -- 6 Primite nefacturate, 7 Toate. Pe fiecare comanda: urmatoarea data asteptata (cea mai apropiata livrare cu rest), procentul primit si facturat
    -- (din legaturile RECEIVE si INVOICE, pe cantitatea de baza) si indicatorul de intarziere (o livrare cu data depasita si rest de primit).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    WITH Base AS (
        SELECT o.Id, o.Number, o.DocDate, o.PartnerId, p.Name AS PartnerName, o.BuyerUserId, o.CurrencyCode, o.[Status], o.Revision, o.ConfirmationRequired,
               o.NetAmount, o.NetAmountRon, o.TotalAmount, o.SentAt, o.RequiredLevel, o.CurrentLevel, o.RowVersion,
               ISNULL(q.TotalBase, 0) AS TotalBase, ISNULL(q.ReceivedBase, 0) AS ReceivedBase, ISNULL(q.InvoicedBase, 0) AS InvoicedBase,
               n.NextExpectedDate, ISNULL(n.OverdueCount, 0) AS OverdueCount
        FROM purch.PurchaseOrder AS o
        JOIN core.Partner AS p ON p.Id = o.PartnerId
        OUTER APPLY (
            SELECT SUM(x.QtyBase) AS TotalBase, SUM(x.Received) AS ReceivedBase, SUM(x.Invoiced) AS InvoicedBase
            FROM (SELECT l.QtyBase,
                         ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d WHERE d.SourceDocumentType = 'Purchasing.PurchaseOrder' AND d.SourceLineId = l.Id
                                   AND d.ConsumptionGroup = 'RECEIVE' AND d.State = 2), 0) AS Received,
                         ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d WHERE d.SourceDocumentType = 'Purchasing.PurchaseOrder' AND d.SourceLineId = l.Id
                                   AND d.ConsumptionGroup = 'INVOICE' AND d.State = 2), 0) AS Invoiced
                  FROM purch.PurchaseOrderLine AS l WHERE l.OrderId = o.Id) AS x) AS q
        OUTER APPLY (
            SELECT MIN(s.ExpectedDate) AS NextExpectedDate, SUM(CASE WHEN s.ExpectedDate < @Today THEN 1 ELSE 0 END) AS OverdueCount
            FROM purch.PurchaseOrderSchedule AS s JOIN purch.PurchaseOrderLine AS l ON l.Id = s.LineId
            WHERE l.OrderId = o.Id AND s.IsOpen = 1 AND l.IsClosed = 0 AND o.[Status] IN (3, 6)
              AND ISNULL(q.TotalBase, 0) > ISNULL(q.ReceivedBase, 0)) AS n
        WHERE o.CompanyId = @CompanyId AND (@PartnerId IS NULL OR o.PartnerId = @PartnerId) AND (@BuyerUserId IS NULL OR o.BuyerUserId = @BuyerUserId)
    )
    SELECT TOP (@Top) b.Id, b.Number, b.DocDate, b.PartnerId, b.PartnerName, b.BuyerUserId, b.CurrencyCode, b.[Status], b.Revision, b.ConfirmationRequired, b.NetAmount,
           b.NetAmountRon, b.TotalAmount, b.SentAt, b.RequiredLevel, b.CurrentLevel, b.NextExpectedDate,
           CAST(CASE WHEN b.TotalBase > 0 THEN b.ReceivedBase * 100.0 / b.TotalBase ELSE 0 END AS decimal(9,2)) AS ReceivedPct,
           CAST(CASE WHEN b.TotalBase > 0 THEN b.InvoicedBase * 100.0 / b.TotalBase ELSE 0 END AS decimal(9,2)) AS InvoicedPct,
           CAST(CASE WHEN b.OverdueCount > 0 THEN 1 ELSE 0 END AS bit) AS IsOverdue, b.RowVersion
    FROM Base AS b
    WHERE (@View = 7)
       OR (@View = 1 AND b.[Status] = 2)
       OR (@View = 2 AND b.[Status] = 5)
       OR (@View = 3 AND b.[Status] = 6 AND b.ConfirmationRequired = 1)
       OR (@View = 4 AND b.[Status] IN (3, 6) AND b.NextExpectedDate BETWEEN @Today AND DATEADD(DAY, 7, @Today))
       OR (@View = 5 AND b.OverdueCount > 0)
       OR (@View = 6 AND b.[Status] IN (3, 4) AND b.ReceivedBase > b.InvoicedBase)
    ORDER BY b.DocDate DESC, b.Id DESC;
END;
