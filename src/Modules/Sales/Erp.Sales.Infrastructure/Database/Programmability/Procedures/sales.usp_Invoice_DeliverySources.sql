CREATE OR ALTER PROCEDURE sales.usp_Invoice_DeliverySources
    @CompanyId        int,
    @NoteIds          nvarchar(max),
    @LineIds          nvarchar(max),
    @ExcludeInvoiceId bigint = NULL
AS
BEGIN
    -- Liniile de aviz cerute de factura (02.03, V5 3.2): toate liniile avizelor din @NoteIds si liniile din @LineIds, ale firmei, fara stornari, cu antetul
    -- avizului, valorile lui (copiate proportional, regula 3), costul iesirii si restul de facturat: cantitatea minus stornarile (validate sau in ciorna) si
    -- legaturile INVOICE in ciorna sau active, fara cele ale facturii @ExcludeInvoiceId. SettledQtyBase = ce a iesit deja din linie, cu valoarea ei din 418:
    -- stornarile, returul nefacturat si numai facturile validate (o factura in ciorna isi ia valoarea la validare).
    -- Starea avizului de stornare (SalesDeliveryNote.Status): 1 ciorna, 3 validat; starea legaturii (DocumentLink.State): 1 ciorna, 2 activa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT d.Id AS DeliveryNoteId, d.Number, d.DocDate, d.[Status] AS NoteStatus, d.IsInvoiceDelivery,
           CAST(CASE WHEN d.ConsignmentWarehouseId IS NULL THEN 0 ELSE 1 END AS bit) AS IsConsignment, d.PartnerId, d.PayerPartnerId, d.DeliveryPointId,
           d.CurrencyCode, d.ExchangeRate, d.CustomerOrderRef, d.DeliveredAt, l.Id AS LineId, l.[LineNo], l.SalesOrderLineId, ol.SalesOrderId, l.ItemVariantId,
           CAST(ISNULL(i.IsStockable, 0) AS bit) AS IsStockable, l.UomId, l.Qty, l.QtyBase, l.ListPrice, l.UnitPrice, l.DiscountPct, l.VatRateId, l.VatPercent,
           l.NetAmount, l.VatAmount, l.NetAmountRon, l.VatAmountRon, l.CustomerItemCode, l.UnitCostRon, i.CnCode,
           CAST(l.QtyBase
                - ISNULL((SELECT SUM(x.QtyBase) FROM sales.SalesDeliveryNoteLine AS x JOIN sales.SalesDeliveryNote AS xd ON xd.Id = x.DeliveryNoteId
                          WHERE x.ReversalOfLineId = l.Id AND xd.[Status] IN (1, 3)), 0)
                - ISNULL((SELECT SUM(k.Qty) FROM core.DocumentLink AS k
                          WHERE k.SourceDocumentType = N'Sales.DeliveryNote' AND k.SourceLineId = l.Id AND k.ConsumptionGroup = 'INVOICE' AND k.State IN (1, 2)
                            AND NOT (k.DestDocumentType = N'Sales.Invoice' AND k.DestDocumentId = ISNULL(@ExcludeInvoiceId, 0))), 0)
                - ISNULL((SELECT SUM(rl.UninvoicedQty) FROM sales.CustomerReturnLine AS rl WHERE rl.DeliveryNoteLineId = l.Id), 0) AS decimal(19,6)) AS OpenQtyBase,
           CAST(ISNULL((SELECT SUM(x.QtyBase) FROM sales.SalesDeliveryNoteLine AS x JOIN sales.SalesDeliveryNote AS xd ON xd.Id = x.DeliveryNoteId
                        WHERE x.ReversalOfLineId = l.Id AND xd.[Status] IN (1, 3)), 0)
                + ISNULL((SELECT SUM(k.Qty) FROM core.DocumentLink AS k
                          WHERE k.SourceDocumentType = N'Sales.DeliveryNote' AND k.SourceLineId = l.Id AND k.ConsumptionGroup = 'INVOICE' AND k.State = 2), 0)
                + ISNULL((SELECT SUM(rl.UninvoicedQty) FROM sales.CustomerReturnLine AS rl WHERE rl.DeliveryNoteLineId = l.Id), 0) AS decimal(19,6)) AS SettledQtyBase
    FROM sales.SalesDeliveryNote AS d
    JOIN sales.SalesDeliveryNoteLine AS l ON l.DeliveryNoteId = d.Id
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    LEFT JOIN core.Item AS i ON i.Id = v.ItemId
    LEFT JOIN sales.SalesOrderLine AS ol ON ol.Id = l.SalesOrderLineId
    WHERE d.CompanyId = @CompanyId AND d.IsReversal = 0
      AND (d.Id IN (SELECT TRY_CAST([value] AS bigint) FROM OPENJSON(@NoteIds)) OR l.Id IN (SELECT TRY_CAST([value] AS bigint) FROM OPENJSON(@LineIds)))
    ORDER BY d.DocDate, d.Id, l.[LineNo];
END;
