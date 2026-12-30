CREATE OR ALTER FUNCTION purch.fn_ReturnCreditQuota (@CompanyId int, @ReceiptLineId bigint, @WithoutReturnId bigint, @WithoutInvoiceId bigint)
RETURNS TABLE
AS
-- Cat se poate credita prin note din retur (FS-RT) pe o linie de NIR (02.04, A5 4.11; R210, R216). QuotaQty = marfa returnata contata ca facturata, plus cea returnata
-- ca nefacturata si facturata dupa aceea (facturat, cel mult receptionat, + returnat ca nefacturat - receptionat); CreditedQty = creditat deja prin note validate.
-- Aceeasi regula la validarea notei (purch.usp_SupplierInvoice_CreditContext) si la stornari: @WithoutReturnId / @WithoutInvoiceId = returul sau factura care se storneaza,
-- judecate ca si cum n-ar mai fi (NULL = niciuna). Dupa orice stornare, CreditedQty ramane cel mult QuotaQty; altfel 408 ar pastra diferenta.
-- Returul validat inainte de R216 (InvoicedQtyBase NULL) intra ca nefacturat, deci limita lui e cea de dinainte. La fel linia receptionata dintr-o factura, cat e legata
-- de ea (purch.fn_ReceiptLineInvoicedBefore): returul ei e contat tot ca facturat, fiindca NIR-ul nu a pus TVA pe 4428, si pentru ce s-a receptionat peste factura;
-- aici conteaza numai legaturile ei cu facturile. Dupa nota „se refactureaza” sau stornarea interna a facturii e o linie ca oricare alta (R218). Doar din firma data.
-- Cifrele (SP-29): SupplierReturn.[Status] 3 si SupplierInvoice.[Status] 3 = validat; DocKind 3 = nota de credit; IsInternalReversal 0 = nota primita de la furnizor.
RETURN
    SELECT k.InvoicedQty + GREATEST(0, LEAST(i.Qty, gl.AcceptedQtyBase) + r.Qty - k.InvoicedQty - gl.AcceptedQtyBase) AS QuotaQty, c.Qty AS CreditedQty
    FROM purch.GoodsReceiptLine AS gl
    JOIN purch.GoodsReceipt AS g ON g.Id = gl.ReceiptId AND g.CompanyId = @CompanyId
    CROSS APPLY (SELECT ISNULL(SUM(f.Qty), 0) AS Qty FROM purch.fn_ReceiptLineInvoices(@CompanyId, gl.Id) AS f
                 WHERE @WithoutInvoiceId IS NULL OR f.InvoiceId <> @WithoutInvoiceId) AS i
    CROSS APPLY (SELECT ISNULL(SUM(rl.QtyBase), 0) AS Qty, ISNULL(SUM(rl.InvoicedQtyBase), 0) AS InvoicedQty
                 FROM purch.SupplierReturnLine AS rl
                 JOIN purch.SupplierReturn AS rr ON rr.Id = rl.ReturnId AND rr.CompanyId = @CompanyId AND rr.[Status] = 3
                 WHERE rl.SourceReceiptLineId = gl.Id AND (@WithoutReturnId IS NULL OR rr.Id <> @WithoutReturnId)) AS r
    CROSS APPLY (SELECT CASE WHEN b.Qty > 0 THEN 0 ELSE r.InvoicedQty END AS InvoicedQty FROM purch.fn_ReceiptLineInvoicedBefore(@CompanyId, gl.Id) AS b) AS k
    CROSS APPLY (SELECT ISNULL(SUM(ABS(nl.QtyBase)), 0) AS Qty
                 FROM purch.SupplierReturnLine AS rl
                 JOIN purch.SupplierInvoiceLine AS nl ON nl.SourceDocumentType = 'Purchasing.SupplierReturn' AND nl.SourceLineId = rl.Id
                 JOIN purch.SupplierInvoice AS n ON n.Id = nl.InvoiceId AND n.CompanyId = @CompanyId AND n.DocKind = 3 AND n.IsInternalReversal = 0 AND n.[Status] = 3
                 WHERE rl.SourceReceiptLineId = gl.Id) AS c
    WHERE gl.Id = @ReceiptLineId;
