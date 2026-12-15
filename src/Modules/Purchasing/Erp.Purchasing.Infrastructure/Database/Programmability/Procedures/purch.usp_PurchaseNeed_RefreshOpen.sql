CREATE OR ALTER PROCEDURE purch.usp_PurchaseNeed_RefreshOpen
    @Id bigint
AS
BEGIN
    -- SP-25, exceptie: procedura interna: apelantul a filtrat documentul pe firma, in aceeasi tranzactie.
    -- Starea liniilor dupa comenzile generate (02.04 A2 4.3 pasul 5): linia cu tot restul consumat pe ORDER (activ sau in ciorna) sau inchisa nu mai e deschisa;
    -- necesarul cu toate liniile consumate se inchide.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE l SET IsOpen = CASE WHEN l.QtyBase - ISNULL(c.Qty, 0) - ISNULL(x.ClosedQty, 0) > 0 THEN 1 ELSE 0 END
    FROM purch.PurchaseNeedLine AS l
    OUTER APPLY (SELECT SUM(d.Qty) AS Qty FROM core.DocumentLink AS d WHERE d.SourceDocumentType = 'Purchasing.PurchaseNeed' AND d.SourceLineId = l.Id
                 AND d.ConsumptionGroup = 'ORDER' AND d.State IN (1, 2)) AS c
    OUTER APPLY (SELECT TOP (1) cl.ClosedQty FROM core.DocumentLineClosure AS cl WHERE cl.SourceDocumentType = 'Purchasing.PurchaseNeed' AND cl.SourceLineId = l.Id
                 AND cl.ConsumptionGroup = 'ORDER' AND cl.ReopenedAt IS NULL) AS x
    WHERE l.NeedId = @Id;

    IF NOT EXISTS (SELECT 1 FROM purch.PurchaseNeedLine WHERE NeedId = @Id AND IsOpen = 1)
       AND EXISTS (SELECT 1 FROM purch.PurchaseNeed WHERE Id = @Id AND [Status] = 3)
        UPDATE purch.PurchaseNeed SET [Status] = 4 WHERE Id = @Id;
END;
