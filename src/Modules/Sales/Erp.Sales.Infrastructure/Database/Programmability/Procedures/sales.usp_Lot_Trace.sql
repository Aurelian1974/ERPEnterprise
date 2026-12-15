CREATE OR ALTER PROCEDURE sales.usp_Lot_Trace
    @CompanyId int,
    @LotCode   nvarchar(50)
AS
BEGIN
    -- Drumul pe lot (02.03, V7 3.6): fiecare linie de aviz validat a firmei care a scos lotul dat (codul exact), fara stornari, cu clientul, varianta,
    -- cantitatea din lot si expirarea, comanda din care vine, facturile care au preluat linia si retururile facute pe ea (numar si cantitate).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT n.Id AS DeliveryNoteId, n.Number AS DeliveryNoteNumber, n.DocDate, n.PartnerId, p.Name AS PartnerName, v.Id AS ItemVariantId, v.Code AS VariantCode,
           v.Name AS VariantName, lt.LotCode, lt.ExpiryDate, lt.QtyBase, o.Id AS OrderId, o.Number AS OrderNumber,
           (SELECT STRING_AGG(CONCAT(CAST(i.Id AS varchar(20)), ':', i.Number), ';') WITHIN GROUP (ORDER BY i.Id)
            FROM sales.SalesInvoiceLine AS il JOIN sales.SalesInvoice AS i ON i.Id = il.InvoiceId
            WHERE il.DeliveryNoteLineId = l.Id AND i.[Status] IN (3, 4, 8) AND i.IsReversal = 0) AS Invoices,
           (SELECT STRING_AGG(CONCAT(CAST(r.Id AS varchar(20)), ':', r.Number), ';') WITHIN GROUP (ORDER BY r.Id)
            FROM sales.CustomerReturnLine AS rl JOIN sales.CustomerReturn AS r ON r.Id = rl.ReturnId
            WHERE rl.DeliveryNoteLineId = l.Id AND r.Number IS NOT NULL) AS [Returns]
    FROM sales.SalesDeliveryNoteLot AS lt
    JOIN sales.SalesDeliveryNoteLine AS l ON l.Id = lt.LineId
    JOIN sales.SalesDeliveryNote AS n ON n.Id = l.DeliveryNoteId
    JOIN core.Partner AS p ON p.Id = n.PartnerId
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    LEFT JOIN sales.SalesOrderLine AS ol ON ol.Id = l.SalesOrderLineId
    LEFT JOIN sales.SalesOrder AS o ON o.Id = ol.SalesOrderId
    WHERE n.CompanyId = @CompanyId AND lt.LotCode = @LotCode AND lt.ReversalOfLotId IS NULL AND n.IsReversal = 0 AND n.[Status] IN (3, 4, 6, 7)
    ORDER BY n.DocDate, n.Id, l.Id;
END;
