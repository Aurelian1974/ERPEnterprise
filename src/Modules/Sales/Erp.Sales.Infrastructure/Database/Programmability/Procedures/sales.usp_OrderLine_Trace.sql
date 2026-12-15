CREATE OR ALTER PROCEDURE sales.usp_OrderLine_Trace
    @CompanyId   int,
    @OrderLineId bigint
AS
BEGIN
    -- Drumul liniei de comanda (02.03, V7 3.6, 4.4), in UM de baza: ofertat, comandat, livrat (avize minus stornari), returnat, facturat, creditat, inchis
    -- fara livrare; apoi facturile liniei cu valoarea ei si totalul facturii, pentru partea incasata (calculata de aplicatie din F3). Lipsa (52020).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM sales.SalesOrderLine AS l JOIN sales.SalesOrder AS o ON o.Id = l.SalesOrderId WHERE l.Id = @OrderLineId AND o.CompanyId = @CompanyId)
        THROW 52020, N'Linia de comandă nu există în firmă.', 1;

    DECLARE @Notes TABLE (LineId bigint NOT NULL PRIMARY KEY, QtyBase decimal(19,6) NOT NULL, IsReversal bit NOT NULL);
    INSERT INTO @Notes
    SELECT dl.Id, dl.QtyBase, n.IsReversal
    FROM sales.SalesDeliveryNoteLine AS dl JOIN sales.SalesDeliveryNote AS n ON n.Id = dl.DeliveryNoteId
    WHERE dl.SalesOrderLineId = @OrderLineId AND n.[Status] IN (3, 4, 6, 7);

    DECLARE @Inv TABLE (LineId bigint NOT NULL PRIMARY KEY, InvoiceId bigint NOT NULL, IsReversal bit NOT NULL, QtyBase decimal(19,6) NOT NULL, NetRon decimal(19,4) NOT NULL);
    INSERT INTO @Inv
    SELECT il.Id, i.Id, i.IsReversal, il.QtyBase, il.NetAmountRon
    FROM sales.SalesInvoiceLine AS il JOIN sales.SalesInvoice AS i ON i.Id = il.InvoiceId
    WHERE i.[Status] IN (3, 4, 8) AND i.IsReversal = 0 AND (il.SalesOrderLineId = @OrderLineId OR il.DeliveryNoteLineId IN (SELECT LineId FROM @Notes));
    INSERT INTO @Inv
    SELECT il.Id, i.Id, 1, il.QtyBase, il.NetAmountRon
    FROM sales.SalesInvoiceLine AS il JOIN sales.SalesInvoice AS i ON i.Id = il.InvoiceId
    WHERE i.[Status] IN (3, 4) AND i.IsReversal = 1 AND il.OriginalInvoiceLineId IN (SELECT LineId FROM @Inv);

    SELECT l.Id AS OrderLineId, v.Code AS VariantCode, v.Name AS VariantName,
           ISNULL((SELECT ql.QtyBase FROM sales.SalesQuoteLine AS ql WHERE ql.Id = l.QuoteLineId), 0) AS QuotedQty, l.QtyBase AS OrderedQty,
           ISNULL((SELECT SUM(CASE WHEN IsReversal = 1 THEN -QtyBase ELSE QtyBase END) FROM @Notes), 0) AS DeliveredQty,
           ISNULL((SELECT SUM(rl.QtyReceived) FROM sales.CustomerReturnLine AS rl JOIN sales.CustomerReturn AS r ON r.Id = rl.ReturnId
                   WHERE rl.DeliveryNoteLineId IN (SELECT LineId FROM @Notes) AND r.[Status] IN (3, 4, 5)), 0) AS ReturnedQty,
           ISNULL((SELECT SUM(QtyBase) FROM @Inv WHERE IsReversal = 0), 0) AS InvoicedQty,
           ISNULL((SELECT -SUM(QtyBase) FROM @Inv WHERE IsReversal = 1), 0) AS CreditedQty, l.ClosedQtyBase AS ClosedQty,
           ISNULL((SELECT SUM(NetRon) FROM @Inv), 0) AS InvoicedRon
    FROM sales.SalesOrderLine AS l LEFT JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    WHERE l.Id = @OrderLineId;

    SELECT x.InvoiceId, SUM(x.NetRon) AS LineValueRon, MAX(i.NetAmountRon) AS InvoiceValueRon, MAX(i.TotalAmountRon) AS InvoiceTotalRon
    FROM @Inv AS x JOIN sales.SalesInvoice AS i ON i.Id = x.InvoiceId
    GROUP BY x.InvoiceId;
END;
GO
