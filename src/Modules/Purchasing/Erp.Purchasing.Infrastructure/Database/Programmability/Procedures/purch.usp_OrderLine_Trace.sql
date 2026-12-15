CREATE OR ALTER PROCEDURE purch.usp_OrderLine_Trace
    @CompanyId   int,
    @OrderLineId bigint
AS
BEGIN
    -- Drumul liniei de comanda (02.04 A7 3.4), in UM de baza: comandat, confirmat, receptionat (numarat), acceptat, refuzat, returnat, facturat, creditat.
    -- Al doilea set: facturile liniei, cu valoarea facturata din linie si valoarea facturii, pentru partea platita (citita din Finante prin IOpenItemAllocationQuery).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Ordered decimal(19,6), @Factor decimal(19,10), @OrderId bigint;
    SELECT @Ordered = l.QtyBase, @Factor = CASE WHEN l.Qty = 0 THEN 1 ELSE l.QtyBase / l.Qty END, @OrderId = o.Id
    FROM purch.PurchaseOrderLine AS l JOIN purch.PurchaseOrder AS o ON o.Id = l.OrderId
    WHERE l.Id = @OrderLineId AND o.CompanyId = @CompanyId;
    IF @OrderId IS NULL
        THROW 53017, N'Linia de comandă nu există.', 1;

    -- Liniile de NIR care au consumat linia (direct sau prin aviz), cu cantitatea preluata.
    DECLARE @R TABLE (ReceiptLineId bigint PRIMARY KEY, Qty decimal(19,6));
    INSERT INTO @R
    SELECT k.DestLineId, SUM(k.Qty) FROM core.DocumentLink AS k
    WHERE k.SourceDocumentType = 'Purchasing.PurchaseOrder' AND k.SourceLineId = @OrderLineId AND k.ConsumptionGroup = 'RECEIVE' AND k.State = 2
      AND k.DestDocumentType = 'Purchasing.GoodsReceipt'
    GROUP BY k.DestLineId;

    -- Liniile de factura: din liniile NIR-ului sau direct din comanda.
    DECLARE @I TABLE (InvoiceLineId bigint PRIMARY KEY, Qty decimal(19,6));
    INSERT INTO @I
    SELECT k.DestLineId, SUM(k.Qty) FROM core.DocumentLink AS k
    WHERE k.ConsumptionGroup = 'INVOICE' AND k.State = 2
      AND ((k.SourceDocumentType = 'Purchasing.GoodsReceipt' AND k.SourceLineId IN (SELECT ReceiptLineId FROM @R))
        OR (k.SourceDocumentType = 'Purchasing.PurchaseOrder' AND k.SourceLineId = @OrderLineId))
    GROUP BY k.DestLineId;

    SELECT @Ordered AS OrderedQty,
           CONVERT(decimal(19,6), ISNULL((SELECT SUM(ISNULL(s.ConfirmedQty, s.Qty)) FROM purch.PurchaseOrderSchedule AS s WHERE s.LineId = @OrderLineId), 0) * @Factor) AS ConfirmedQty,
           CONVERT(decimal(19,6), ISNULL((SELECT SUM((ISNULL(gl.AcceptedQty, 0) + ISNULL(gl.RefusedQty, 0)) * gl.UomFactor) FROM purch.GoodsReceiptLine AS gl
                                          JOIN @R AS r ON r.ReceiptLineId = gl.Id JOIN purch.GoodsReceipt AS g ON g.Id = gl.ReceiptId AND g.[Status] = 3), 0)) AS ReceivedQty,
           CONVERT(decimal(19,6), ISNULL((SELECT SUM(gl.AcceptedQtyBase) FROM purch.GoodsReceiptLine AS gl JOIN @R AS r ON r.ReceiptLineId = gl.Id
                                          JOIN purch.GoodsReceipt AS g ON g.Id = gl.ReceiptId AND g.[Status] = 3), 0)) AS AcceptedQty,
           CONVERT(decimal(19,6), ISNULL((SELECT SUM(ISNULL(gl.RefusedQty, 0) * gl.UomFactor) FROM purch.GoodsReceiptLine AS gl JOIN @R AS r ON r.ReceiptLineId = gl.Id
                                          JOIN purch.GoodsReceipt AS g ON g.Id = gl.ReceiptId AND g.[Status] = 3), 0)) AS RefusedQty,
           CONVERT(decimal(19,6), ISNULL((SELECT SUM(k.Qty) FROM core.DocumentLink AS k WHERE k.SourceDocumentType = 'Purchasing.GoodsReceipt'
                                          AND k.SourceLineId IN (SELECT ReceiptLineId FROM @R) AND k.ConsumptionGroup = 'RETURN' AND k.State = 2), 0)) AS ReturnedQty,
           CONVERT(decimal(19,6), ISNULL((SELECT SUM(Qty) FROM @I), 0)) AS InvoicedQty,
           CONVERT(decimal(19,6), ISNULL((SELECT SUM(k.Qty) FROM core.DocumentLink AS k WHERE k.SourceDocumentType = 'Purchasing.SupplierInvoice'
                                          AND k.SourceLineId IN (SELECT InvoiceLineId FROM @I) AND k.ConsumptionGroup = 'CREDIT' AND k.State = 2), 0)) AS CreditedQty;

    SELECT il.InvoiceId, CONVERT(decimal(19,4), SUM(CASE WHEN il.QtyBase = 0 THEN 0 ELSE il.NetAmountRon * i.Qty / il.QtyBase END)) AS LineValueRon,
           MAX(inv.NetAmountRon) AS InvoiceValueRon, MAX(inv.TotalAmountRon) AS InvoiceTotalRon
    FROM @I AS i JOIN purch.SupplierInvoiceLine AS il ON il.Id = i.InvoiceLineId JOIN purch.SupplierInvoice AS inv ON inv.Id = il.InvoiceId
    WHERE inv.[Status] = 3
    GROUP BY il.InvoiceId;
END;
GO
