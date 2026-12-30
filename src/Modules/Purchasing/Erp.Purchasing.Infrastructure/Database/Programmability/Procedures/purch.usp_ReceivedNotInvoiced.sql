CREATE OR ALTER PROCEDURE purch.usp_ReceivedNotInvoiced
    @CompanyId int,
    @AsOf      date
AS
BEGIN
    -- NIR-urile validate pana la data data, nefacturate (02.04, A4 4.7, 6, 10; IReceivedNotInvoiced): pe NIR, valoarea fara TVA si TVA-ul in lei pentru partea din
    -- cantitatea acceptata care nu e facturata (purch.fn_ReceiptLineInvoicedQty: facturile facute din NIR si factura din care s-a facut NIR-ul; dupa nota „se refactureaza”
    -- sau stornarea interna a facturii aceleia marfa redevine nefacturata, R218). Valoarea liniei se inmulteste cu cantitatea nefacturata si abia apoi se imparte la
    -- cea acceptata: impartirea intai ar pastra 6 zecimale din fractiune si ar pierde bani la valori mari. Cantitatea nefacturata ramane decimal(19,6): cu suma din
    -- legaturi, decimal(38,6), SQL Server ar rotunji produsul la 6 zecimale si ar gresi la cantitati foarte mici (grame tinute in kg). NIR-ul complet facturat dispare.
    -- Linia legata de factura din care s-a facut nu are TVA aici: NIR-ul nu l-a pus pe 408 si 4428, nici pentru ce s-a primit peste factura. Facturile nerecepționate (cu minus) se adauga la A5.
    -- Liniile stornate (A4 4.10) nu mai apar de la data NIR-ului de stornare.
    -- Cifrele (SP-29): GoodsReceipt.[Status] 3 = validat, 4 = stornat; IsFromInvoice 1 = linia e legata de factura din care s-a facut NIR-ul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.PartnerId, r.Id AS DocumentId, CAST('GoodsReceipt' AS varchar(20)) AS DocumentType, r.Number, r.ReceiptDate AS [Date],
           CAST(SUM(x.NetAmountRon) AS decimal(19,4)) AS NetAmountRon, CAST(SUM(x.VatAmountRon) AS decimal(19,4)) AS VatAmountRon
    FROM purch.GoodsReceipt AS r
    JOIN purch.GoodsReceiptLine AS l ON l.ReceiptId = r.Id AND l.AcceptedQty > 0
         AND NOT EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS rv JOIN purch.GoodsReceipt AS rr ON rr.Id = rv.ReceiptId WHERE rv.ReversalOfLineId = l.Id AND rr.AccountingDate <= @AsOf)
    CROSS APPLY purch.fn_ReceiptLineInvoicedQty(@CompanyId, l.Id) AS inv
    CROSS APPLY (SELECT CAST(CASE WHEN inv.Qty >= l.AcceptedQtyBase THEN 0 ELSE l.AcceptedQtyBase - inv.Qty END AS decimal(19,6)) AS Qty) AS o
    CROSS APPLY (SELECT l.NetAmountRon * o.Qty / l.AcceptedQtyBase AS NetAmountRon,
                        CASE WHEN inv.IsFromInvoice = 1 THEN 0 ELSE l.VatAmountRon * o.Qty / l.AcceptedQtyBase END AS VatAmountRon) AS x
    WHERE r.CompanyId = @CompanyId AND r.[Status] IN (3, 4) AND r.IsReversal = 0 AND r.AccountingDate <= @AsOf AND r.Number IS NOT NULL
    GROUP BY r.PartnerId, r.Id, r.Number, r.ReceiptDate
    HAVING SUM(x.NetAmountRon) <> 0 OR SUM(x.VatAmountRon) <> 0
    ORDER BY r.PartnerId, r.ReceiptDate, r.Id;
END;
