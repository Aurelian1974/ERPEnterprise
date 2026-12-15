CREATE OR ALTER PROCEDURE purch.usp_Rfq_RefreshStatus
    @RfqId bigint
AS
BEGIN
    -- SP-25, exceptie: procedura interna: apelantul a filtrat documentul pe firma, in aceeasi tranzactie.
    -- Dupa comenzile din oferte (02.04 A2 3.4, 3.5): oferta acceptata cu toate liniile acceptate preluate pe ORDER se inchide; cererea atribuita cu toate ofertele
    -- acceptate inchise se inchide.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE q SET [Status] = 4
    FROM purch.SupplierQuotation AS q
    WHERE q.RfqId = @RfqId AND q.[Status] = 5
      AND NOT EXISTS (SELECT 1 FROM purch.SupplierQuotationLine AS l
                      CROSS APPLY (SELECT SUM(a.AwardedQty * rl.UomFactor) AS Qty FROM purch.RfqAward AS a JOIN purch.RfqLine AS rl ON rl.Id = a.RfqLineId
                                   WHERE a.QuotationLineId = l.Id) AS w
                      OUTER APPLY (SELECT SUM(d.Qty) AS Qty FROM core.DocumentLink AS d WHERE d.SourceDocumentType = 'Purchasing.SupplierQuotation'
                                   AND d.SourceLineId = l.Id AND d.ConsumptionGroup = 'ORDER' AND d.State IN (1, 2)) AS c
                      WHERE l.QuotationId = q.Id AND l.Decision = 1 AND ISNULL(c.Qty, 0) < w.Qty);

    UPDATE r SET [Status] = 4
    FROM purch.Rfq AS r
    WHERE r.Id = @RfqId AND r.[Status] = 5 AND NOT EXISTS (SELECT 1 FROM purch.SupplierQuotation WHERE RfqId = @RfqId AND [Status] = 5);
END;
GO
