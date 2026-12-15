CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrder_AwardSnapshot
    @CompanyId int,
    @OrderId   bigint
AS
BEGIN
    -- Instantaneul atribuirii pentru aprobatorul comenzii CF-OF (02.04 A2 3.5.1, decizia 12; A3 4.2 pasul 2): pentru fiecare linie de oferta din care s-a generat
    -- comanda, randurile atribuirii pe linia de cerere: ofertele primite, pretul comparabil ales si cel mai bun (cu furnizorul lui), motivul, cine si cand a decis.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Number AS RfqNumber, rl.LineNumber AS RfqLineNumber, COALESCE(v.Code + N' · ' + v.Name, rl.Description) AS Item, a.AwardedQty,
           q.Number AS QuotationNumber, p.Name AS SupplierName, a.ComparablePriceRon, a.BestComparablePriceRon, bp.Name AS BestSupplierName,
           a.QuotesReceived, a.IsBest, a.Reason, u.UserName AS DecidedByName, a.DecidedAt
    FROM purch.PurchaseOrder AS o
    JOIN purch.RfqAward AS a ON a.QuotationLineId IN (
            SELECT d.SourceLineId FROM core.DocumentLink AS d
            WHERE d.DestDocumentType = 'Purchasing.PurchaseOrder' AND d.DestDocumentId = o.Id AND d.SourceDocumentType = 'Purchasing.SupplierQuotation'
              AND d.ConsumptionGroup = 'ORDER' AND d.State IN (1, 2))
    JOIN purch.Rfq AS r ON r.Id = a.RfqId
    JOIN purch.RfqLine AS rl ON rl.Id = a.RfqLineId
    LEFT JOIN core.ItemVariant AS v ON v.Id = rl.ItemVariantId
    JOIN purch.SupplierQuotationLine AS ql ON ql.Id = a.QuotationLineId
    JOIN purch.SupplierQuotation AS q ON q.Id = ql.QuotationId
    JOIN core.Partner AS p ON p.Id = q.PartnerId
    JOIN purch.SupplierQuotationLine AS bl ON bl.Id = a.BestQuotationLineId
    JOIN purch.SupplierQuotation AS bq ON bq.Id = bl.QuotationId
    JOIN core.Partner AS bp ON bp.Id = bq.PartnerId
    JOIN core.[User] AS u ON u.Id = a.DecidedBy
    WHERE o.Id = @OrderId AND o.CompanyId = @CompanyId
    ORDER BY rl.LineNumber, a.Id;
END;
