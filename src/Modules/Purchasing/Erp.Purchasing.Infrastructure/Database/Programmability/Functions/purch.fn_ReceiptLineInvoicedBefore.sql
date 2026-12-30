CREATE OR ALTER FUNCTION purch.fn_ReceiptLineInvoicedBefore (@CompanyId int, @ReceiptLineId bigint)
RETURNS TABLE
AS
-- Cat din linia de NIR era facturat inaintea receptiei (02.04, A4 4.7, A5 4.11; R218): legaturile active factura -> NIR (grupul RECEIVE, NIR-ul facut din factura). NIR-ul
-- nu a pus TVA pe 4428 pentru ea, fiindca factura l-a dedus deja. Dupa nota „se refactureaza” sau dupa stornarea interna a facturii legatura e inactiva, iar linia devine
-- marfa nefacturata, cu TVA-ul pe 4428, desi sursa ei (purch.GoodsReceiptLineSource) ramane factura. Un rand, cu 0 fara legaturi; doar din firma data.
-- Qty = cantitatea receptionata din factura; CoveredQty = cat din ea e chiar pe factura: ce s-a receptionat peste linia facturii (acceptat peste toleranta) nu e facturat
-- inca si ramane de facturat. Linia facturii se umple in ordinea receptiilor.
-- Legatura se cauta pe linia de factura a sursei (IX_DocumentLink_SourceLine), nu pe NIR: altfel fiecare linie ar citi toate legaturile NIR-ului.
-- Cifrele (SP-29): core.DocumentLink.State 2 = legatura activa.
RETURN
    SELECT ISNULL(SUM(d.Qty), 0) AS Qty,
           ISNULL(SUM(CASE WHEN e.Qty >= il.QtyBase THEN 0 WHEN e.Qty + d.Qty > il.QtyBase THEN il.QtyBase - e.Qty ELSE d.Qty END), 0) AS CoveredQty
    FROM purch.GoodsReceiptLineSource AS s
    JOIN core.DocumentLink AS d ON d.SourceDocumentType = 'Purchasing.SupplierInvoice' AND d.SourceLineId = s.SourceLineId AND d.ConsumptionGroup = 'RECEIVE'
                               AND d.DestDocumentType = 'Purchasing.GoodsReceipt' AND d.DestLineId = s.LineId
    JOIN purch.SupplierInvoiceLine AS il ON il.Id = d.SourceLineId
    CROSS APPLY (SELECT ISNULL(SUM(x.Qty), 0) AS Qty FROM core.DocumentLink AS x
                 WHERE x.CompanyId = @CompanyId AND x.SourceDocumentType = 'Purchasing.SupplierInvoice' AND x.SourceLineId = d.SourceLineId
                   AND x.ConsumptionGroup = 'RECEIVE' AND x.State = 2 AND x.Id < d.Id) AS e
    WHERE s.LineId = @ReceiptLineId AND s.SourceDocumentType = 'Purchasing.SupplierInvoice' AND d.CompanyId = @CompanyId AND d.State = 2;
