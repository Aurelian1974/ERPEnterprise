CREATE OR ALTER FUNCTION purch.fn_ReceiptLineToInvoice (@CompanyId int, @ReceiptLineId bigint)
RETURNS TABLE
AS
-- Cat mai e de facturat din linia de NIR (02.04, A5 4.1 pasul 4, 4.3; R315), aceeasi socoteala la sursele propuse in inbox si la factura cu receptie scrisa de mana:
-- Qty = cantitatea acceptata, fara facturile facute din linie (si cele in ciorna) si fara ce era pe factura sosita inaintea marfii (purch.fn_ReceiptLineInvoicedBefore, R218).
-- KeptQty = ce a ramas din Qty dupa marfa nefacturata returnata furnizorului (fara partea contata ca facturata, InvoicedQtyBase, R216), adica marfa nefacturata inca primita.
-- Un rest mai mic de o miime din cantitatea acceptata si de o unitate de baza e rotunjirea unitatii furnizorului, nu marfa, si se intoarce 0: 100 BUC facturate ca 8,333 BAX
-- de 12 (99,996) lasa 0,004; din 10.000 BUC, 5 nefacturate raman marfa.
-- Linia de factura eliberata de o nota de credit „se refactureaza” validata nu mai ocupa NIR-ul (A5 4.11, R210). Un rand; firma NIR-ului o verifica apelantul.
-- Cifrele (SP-29): facturile care ocupa NIR-ul: purch.SupplierInvoice.[Status] 1 = ciorna, 2 = in aprobare, 3 = validata si DocKind 1 = factura (nu avans, nu nota de
-- credit); nota: DocKind 3 = nota de credit, IsInternalReversal 0 = primita de la furnizor, [Status] 3 = validata, CreditReason 2 = se refactureaza; returul:
-- purch.SupplierReturn.[Status] 3 = validat.
RETURN
    SELECT CASE WHEN rest.Qty < rounding.Qty THEN 0 ELSE rest.Qty END AS Qty,
           CASE WHEN rest.Qty - back.Qty < rounding.Qty THEN 0 ELSE rest.Qty - back.Qty END AS KeptQty
    FROM purch.GoodsReceiptLine AS gl
    CROSS APPLY purch.fn_ReceiptLineInvoicedBefore(@CompanyId, gl.Id) AS b
    OUTER APPLY (SELECT SUM(o.QtyBase) AS Qty FROM purch.SupplierInvoiceLine AS o JOIN purch.SupplierInvoice AS oi ON oi.Id = o.InvoiceId
                 WHERE o.SourceDocumentType = 'Purchasing.GoodsReceipt' AND o.SourceLineId = gl.Id AND oi.[Status] IN (1, 2, 3) AND oi.DocKind = 1
                   AND NOT EXISTS (SELECT 1 FROM purch.SupplierInvoiceLine AS nl JOIN purch.SupplierInvoice AS n ON n.Id = nl.InvoiceId
                                   WHERE nl.SourceDocumentType = 'Purchasing.SupplierInvoice' AND nl.SourceLineId = o.Id
                                     AND n.DocKind = 3 AND n.IsInternalReversal = 0 AND n.[Status] = 3 AND n.CreditReason = 2)) AS inv
    CROSS APPLY (SELECT ISNULL(SUM(x.QtyBase - ISNULL(x.InvoicedQtyBase, 0)), 0) AS Qty FROM purch.SupplierReturnLine AS x JOIN purch.SupplierReturn AS sr ON sr.Id = x.ReturnId
                 WHERE x.SourceReceiptLineId = gl.Id AND sr.CompanyId = @CompanyId AND sr.[Status] = 3) AS back
    CROSS APPLY (SELECT gl.AcceptedQtyBase - ISNULL(inv.Qty, 0) - b.CoveredQty AS Qty) AS rest
    CROSS APPLY (SELECT LEAST(gl.AcceptedQtyBase * 0.001, 1) AS Qty) AS rounding
    WHERE gl.Id = @ReceiptLineId;
