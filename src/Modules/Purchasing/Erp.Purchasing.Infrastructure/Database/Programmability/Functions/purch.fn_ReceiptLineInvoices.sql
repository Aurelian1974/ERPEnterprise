CREATE OR ALTER FUNCTION purch.fn_ReceiptLineInvoices (@CompanyId int, @ReceiptLineId bigint)
RETURNS TABLE
AS
-- Facturile validate ale unei linii de NIR (02.04, A5 4.11; R160, R216), cate un rand pe factura: Qty = cantitatea legata activ de linie, in ambele sensuri (NIR -> factura,
-- grupul INVOICE; factura -> NIR, grupul RECEIVE, la factura sosita inaintea marfii). CreditedQty = cat din ea au creditat notele din retur (FS-RT) validate, dupa factura
-- pastrata pe linia notei. ReservedQty = cat din ea nu mai poate lua alta marfa returnata: pe fiecare linie de retur validat, cea mai mare dintre cantitatea contata ca
-- facturata pe factura aceasta si cantitatea creditata din ea (nota nu ia a doua oara ce a rezervat returul ei). Doar din firma data.
-- Cifrele (SP-29): core.DocumentLink.State 2 = legatura activa; SupplierInvoice.[Status] 3 si SupplierReturn.[Status] 3 = validat; DocKind 3 = nota de credit;
-- IsInternalReversal 0 = nota primita de la furnizor (nu stornarea interna).
RETURN
    SELECT q.InvoiceId, q.Qty, ISNULL(u.CreditedQty, 0) AS CreditedQty, ISNULL(u.ReservedQty, 0) AS ReservedQty
    FROM (SELECT x.InvoiceId, SUM(x.Qty) AS Qty
          FROM (SELECT d.DestDocumentId AS InvoiceId, d.Qty
                FROM core.DocumentLink AS d
                WHERE d.CompanyId = @CompanyId AND d.SourceDocumentType = 'Purchasing.GoodsReceipt' AND d.SourceLineId = @ReceiptLineId AND d.ConsumptionGroup = 'INVOICE'
                  AND d.DestDocumentType = 'Purchasing.SupplierInvoice' AND d.State = 2
                UNION ALL
                SELECT d.SourceDocumentId, d.Qty
                FROM purch.GoodsReceiptLine AS gl
                JOIN core.DocumentLink AS d ON d.DestDocumentType = 'Purchasing.GoodsReceipt' AND d.DestDocumentId = gl.ReceiptId AND d.DestLineId = gl.Id
                WHERE gl.Id = @ReceiptLineId AND d.CompanyId = @CompanyId AND d.SourceDocumentType = 'Purchasing.SupplierInvoice' AND d.ConsumptionGroup = 'RECEIVE'
                  AND d.State = 2) AS x
          JOIN purch.SupplierInvoice AS i ON i.Id = x.InvoiceId AND i.CompanyId = @CompanyId AND i.[Status] = 3
          GROUP BY x.InvoiceId) AS q
    OUTER APPLY (SELECT SUM(l.CreditedQty) AS CreditedQty, SUM(GREATEST(l.KeptQty, l.CreditedQty)) AS ReservedQty
                 FROM (SELECT CASE WHEN rl.InvoiceId = q.InvoiceId THEN rl.InvoicedQtyBase ELSE 0 END AS KeptQty, ISNULL(n.Qty, 0) AS CreditedQty
                       FROM purch.SupplierReturnLine AS rl
                       JOIN purch.SupplierReturn AS r ON r.Id = rl.ReturnId AND r.CompanyId = @CompanyId AND r.[Status] = 3
                       OUTER APPLY (SELECT SUM(ABS(nl.QtyBase)) AS Qty
                                    FROM purch.SupplierInvoiceLine AS nl
                                    JOIN purch.SupplierInvoice AS ni ON ni.Id = nl.InvoiceId AND ni.CompanyId = @CompanyId AND ni.DocKind = 3 AND ni.IsInternalReversal = 0
                                                                    AND ni.[Status] = 3
                                    WHERE nl.SourceDocumentType = 'Purchasing.SupplierReturn' AND nl.SourceLineId = rl.Id AND nl.CreditedInvoiceId = q.InvoiceId) AS n
                       WHERE rl.SourceReceiptLineId = @ReceiptLineId) AS l) AS u;
