CREATE OR ALTER PROCEDURE purch.usp_ReceivedNotInvoiced
    @CompanyId int,
    @AsOf      date
AS
BEGIN
    -- NIR-urile validate pana la data data, nefacturate (02.04, A4 4.7, 6, 10; IReceivedNotInvoiced): pe NIR, valoarea fara TVA si TVA-ul in lei pentru partea din
    -- cantitatea acceptata care nu e inca preluata de o factura (legaturile INVOICE active). Fractiunea nefacturata a fiecarei linii se aplica valorii ei; NIR-ul
    -- complet facturat dispare. Facturile nerecepționate (cu minus) se adauga la A5. Liniile stornate (A4 4.10) nu mai apar de la data NIR-ului de stornare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.PartnerId, r.Id AS DocumentId, CAST('GoodsReceipt' AS varchar(20)) AS DocumentType, r.Number, r.ReceiptDate AS [Date],
           CAST(SUM(l.NetAmountRon * x.Open_) AS decimal(19,4)) AS NetAmountRon, CAST(SUM(l.VatAmountRon * x.Open_) AS decimal(19,4)) AS VatAmountRon
    FROM purch.GoodsReceipt AS r
    JOIN purch.GoodsReceiptLine AS l ON l.ReceiptId = r.Id AND l.AcceptedQty > 0
         AND NOT EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS rv JOIN purch.GoodsReceipt AS rr ON rr.Id = rv.ReceiptId WHERE rv.ReversalOfLineId = l.Id AND rr.AccountingDate <= @AsOf)
    CROSS APPLY (SELECT CASE WHEN inv.Invoiced >= l.AcceptedQtyBase THEN CAST(0 AS decimal(19,8))
                             ELSE CAST(1 - inv.Invoiced / l.AcceptedQtyBase AS decimal(19,8)) END AS Open_
                 FROM (SELECT ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d WHERE d.SourceDocumentType = 'Purchasing.GoodsReceipt' AND d.SourceLineId = l.Id
                                        AND d.ConsumptionGroup = 'INVOICE' AND d.State = 2), 0) AS Invoiced) AS inv) AS x
    WHERE r.CompanyId = @CompanyId AND r.[Status] IN (3, 4) AND r.IsReversal = 0 AND r.AccountingDate <= @AsOf AND r.Number IS NOT NULL
    GROUP BY r.PartnerId, r.Id, r.Number, r.ReceiptDate
    HAVING SUM(l.NetAmountRon * x.Open_) <> 0 OR SUM(l.VatAmountRon * x.Open_) <> 0
    ORDER BY r.PartnerId, r.ReceiptDate, r.Id;
END;
