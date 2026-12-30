CREATE OR ALTER FUNCTION purch.fn_ReceiptLineInvoicedQty (@CompanyId int, @ReceiptLineId bigint)
RETURNS TABLE
AS
-- Cat din linia de NIR e facturat (02.04, A4 4.7; R218), aceeasi socoteala in fisa si listele NIR-ului, in drumul documentului, in tabloul de bord si in „receptionat si
-- nefacturat”: Qty = legaturile INVOICE active (factura facuta din NIR) + ce era pe factura sosita inaintea marfii (purch.fn_ReceiptLineInvoicedBefore).
-- IsFromInvoice 1 = linia e legata activ de factura din care s-a facut: NIR-ul nu a pus TVA pe 4428 pentru nicio parte a ei, nici pentru ce s-a primit peste factura.
-- Un rand, cu 0 fara legaturi; doar din firma data. Cifrele (SP-29): core.DocumentLink.State 2 = legatura activa.
RETURN
    SELECT i.Qty + b.CoveredQty AS Qty, CAST(CASE WHEN b.Qty > 0 THEN 1 ELSE 0 END AS bit) AS IsFromInvoice
    FROM purch.fn_ReceiptLineInvoicedBefore(@CompanyId, @ReceiptLineId) AS b
    CROSS JOIN (SELECT ISNULL(SUM(d.Qty), 0) AS Qty FROM core.DocumentLink AS d
                WHERE d.CompanyId = @CompanyId AND d.SourceDocumentType = 'Purchasing.GoodsReceipt' AND d.SourceLineId = @ReceiptLineId AND d.ConsumptionGroup = 'INVOICE'
                  AND d.State = 2) AS i;
