CREATE OR ALTER PROCEDURE sales.usp_Invoice_OrderSources
    @CompanyId        int,
    @OrderIds         nvarchar(max),
    @LineIds          nvarchar(max),
    @ExcludeInvoiceId bigint = NULL
AS
BEGIN
    -- Liniile de comanda cerute de factura din comanda (02.03, V5 3.1, FV-CV): toate liniile de articol ale comenzilor din @OrderIds si liniile din @LineIds,
    -- ale firmei, cu antetul comenzii si restul de facturat: cantitatea fara partea inchisa (plus stornarile, ca sursa legaturilor) minus legaturile INVOICE
    -- in ciorna sau active, fara cele ale facturii @ExcludeInvoiceId.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT o.Id AS SalesOrderId, o.Number, o.[Status] AS OrderStatus, o.PartnerId, o.PayerPartnerId, o.DeliveryPointId, o.CurrencyCode, o.CustomerOrderRef,
           o.PaymentTermDays, o.PaymentMethodId, o.SalesAgentId, l.Id AS LineId, l.ItemVariantId, CAST(ISNULL(i.IsStockable, 0) AS bit) AS IsStockable, l.UomId,
           l.Qty, l.QtyBase, l.ListPrice, l.UnitPrice, l.ManualDiscountPct AS DiscountPct, l.VatRateId, ISNULL(l.VatPercent, 0) AS VatPercent, l.NetAmount,
           l.VatAmount, l.CustomerItemCode,
           CAST(l.QtyBase - l.ClosedQtyBase + ISNULL(dv.ReversedQtyBase, 0)
                - ISNULL((SELECT SUM(k.Qty) FROM core.DocumentLink AS k
                          WHERE k.SourceDocumentType = N'Sales.Order' AND k.SourceLineId = l.Id AND k.ConsumptionGroup = 'INVOICE' AND k.State IN (1, 2)
                            AND NOT (k.DestDocumentType = N'Sales.Invoice' AND k.DestDocumentId = ISNULL(@ExcludeInvoiceId, 0))), 0) AS decimal(19,6)) AS OpenQtyBase
    FROM sales.SalesOrder AS o
    JOIN sales.SalesOrderLine AS l ON l.SalesOrderId = o.Id AND l.LineKind = 1
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    LEFT JOIN core.Item AS i ON i.Id = v.ItemId
    LEFT JOIN sales.fn_SalesOrderLineDelivery(@CompanyId) AS dv ON dv.SalesOrderLineId = l.Id
    WHERE o.CompanyId = @CompanyId
      AND (o.Id IN (SELECT TRY_CAST([value] AS bigint) FROM OPENJSON(@OrderIds)) OR l.Id IN (SELECT TRY_CAST([value] AS bigint) FROM OPENJSON(@LineIds)))
    ORDER BY o.Id, l.[LineNo];
END;
