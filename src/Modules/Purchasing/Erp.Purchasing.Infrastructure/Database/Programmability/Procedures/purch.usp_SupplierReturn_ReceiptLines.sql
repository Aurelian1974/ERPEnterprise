CREATE OR ALTER PROCEDURE purch.usp_SupplierReturn_ReceiptLines
    @CompanyId int,
    @LineIds   core.BigIdList READONLY
AS
BEGIN
    -- Liniile de NIR de returnat (02.04, A4 4.11), cu randurile lor de urmarire: pretul, costul si TVA-ul liniei, lotul si seria randului, cantitatea deja returnata din rand
    -- (ciorne si validate) si, pe linie, cea returnata validat ca nefacturata si cea facturata, ca handlerul sa imparta cantitatea pe loturi si sa calculeze TVA-ul
    -- nefacturat. Returnat ca nefacturat (LineReturnedUninvoicedBase, R216) = cantitatea retururilor validate fara cea contata ca facturata: marfa aceea o acopera
    -- facturile, deci nu scade ce a mai ramas nefacturat; la returul validat inainte de R216 (InvoicedQtyBase NULL), toata cantitatea.
    -- Facturat (InvoicedBase) = legaturile INVOICE active; linia receptionata dintr-o factura (purch.fn_ReceiptLineInvoicedBefore) e facturata toata: NIR-ul ei nu a
    -- pus TVA pe 4428 (A4 4.7), deci nici returul nu are ce scoate. Dupa nota „se refactureaza” sau stornarea interna a facturii e marfa nefacturata, cu TVA-ul pe 4428
    -- (R218). EntryCostRon = valoarea cu care randul a intrat in stoc (NULL la NIR-urile dinainte de R313); EntryReturnedBase, EntryReturnedCostRon = cat a iesit deja din el,
    -- prin retururi validate. Doar NIR-urile validate, nestornate, ale firmei. @LineIds = liniile de NIR cerute (core.BigIdList).
    -- Cifrele (SP-29): GoodsReceipt.Status 3 Validat; SupplierReturn.Status 1 Ciorna, 3 Validat; core.DocumentLink.State 2 legatura activa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id AS ReceiptId, r.Number AS ReceiptNumber, r.PartnerId, r.DepotId, r.WarehouseId, r.CurrencyCode, r.ExchangeRate, l.Id AS LineId, l.ItemVariantId, l.UomId,
           l.UomFactor, l.AcceptedQtyBase, l.UnitPrice, l.DiscountPct, l.VatRateId, vr.[Percent] AS VatPercent, l.UnitCostRon, l.CostCenterId, l.ProjectId,
           t.Id AS TrackingId, t.Seq, t.QtyBase AS TrackingQtyBase, t.LotId, t.LotCode, t.SerialId, t.SerialNo,
           ISNULL((SELECT SUM(x.QtyBase) FROM purch.SupplierReturnLine AS x JOIN purch.SupplierReturn AS sr ON sr.Id = x.ReturnId
                   WHERE x.SourceTrackingId = t.Id AND sr.[Status] IN (1, 3)), 0) AS ReturnedBase,
           ISNULL((SELECT SUM(x.QtyBase - ISNULL(x.InvoicedQtyBase, 0)) FROM purch.SupplierReturnLine AS x JOIN purch.SupplierReturn AS sr ON sr.Id = x.ReturnId
                   WHERE x.SourceReceiptLineId = l.Id AND sr.[Status] = 3), 0) AS LineReturnedUninvoicedBase,
           CASE WHEN EXISTS (SELECT 1 FROM purch.fn_ReceiptLineInvoicedBefore(@CompanyId, l.Id) AS b WHERE b.Qty > 0)
                THEN l.AcceptedQtyBase
                ELSE ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d
                             WHERE d.SourceModule = 'purch' AND d.SourceDocumentType = 'Purchasing.GoodsReceipt' AND d.SourceLineId = l.Id AND d.ConsumptionGroup = 'INVOICE'
                               AND d.State = 2), 0) END AS InvoicedBase,
           t.CostAmountRon AS EntryCostRon, back.QtyBase AS EntryReturnedBase, back.CostRon AS EntryReturnedCostRon
    FROM purch.GoodsReceiptLine AS l
    JOIN purch.GoodsReceipt AS r ON r.Id = l.ReceiptId
    JOIN core.VatRate AS vr ON vr.Id = l.VatRateId
    JOIN purch.GoodsReceiptLineTracking AS t ON t.LineId = l.Id
    CROSS APPLY (SELECT ISNULL(SUM(x.QtyBase), 0) AS QtyBase, ISNULL(SUM(x.CostAmountRon), 0) AS CostRon
                 FROM purch.SupplierReturnLine AS x JOIN purch.SupplierReturn AS sr ON sr.Id = x.ReturnId
                 WHERE x.SourceTrackingId = t.Id AND sr.[Status] = 3) AS back
    WHERE r.CompanyId = @CompanyId AND r.[Status] = 3 AND r.IsReversal = 0
      AND l.Id IN (SELECT i.Id FROM @LineIds AS i)
      AND NOT EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS x WHERE x.ReversalOfLineId = l.Id)
    ORDER BY l.Id, t.Seq;
END;
