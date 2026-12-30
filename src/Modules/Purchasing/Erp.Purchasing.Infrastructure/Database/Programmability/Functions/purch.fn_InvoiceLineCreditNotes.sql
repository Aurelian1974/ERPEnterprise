CREATE OR ALTER FUNCTION purch.fn_InvoiceLineCreditNotes (@CompanyId int, @InvoiceLineId bigint)
RETURNS TABLE
AS
-- Notele de credit primite care scad o linie de factura (02.04, A5 4.11; R214), cate un rand pe linia de nota, in ciorna sau validate (cele anulate si stornate lipsesc):
-- nota din factura (FS-FF, IsRebate 0) scade cantitatea si valoarea liniei, reducerea de pret (R212, IsRebate 1) numai valoarea. Cantitatea si sumele sunt ale notei, deci
-- cu minus. AssetRestRon = restul de rotunjire al liniei de imobilizare, scos de pe 231 de nota care i-a luat ultimele bucati sau toata valoarea (0 la celelalte).
-- IsReinvoiced 1 = nota „se refactureaza”, care elibereaza NIR-ul liniei (R218). Doar din firma data.
-- Cifrele (SP-29): SupplierInvoice.DocKind 3 = nota de credit; IsInternalReversal 0 = nota primita de la furnizor; [Status] 1 = ciorna, 2 = in aprobare, 3 = validata;
-- CreditReason 2 = se refactureaza, 3 = reducere de pret; NonStockAssetKind 0 = linie obisnuita, 1 = mijloc fix, 2 = investitie in curs.
RETURN
    SELECT n.Id AS NoteId, COALESCE(n.Number, n.SupplierDocNo) AS NoteNumber, n.[Status], CAST(CASE WHEN n.CreditReason = 3 THEN 1 ELSE 0 END AS bit) AS IsRebate,
           CAST(CASE WHEN n.CreditReason = 2 THEN 1 ELSE 0 END AS bit) AS IsReinvoiced, nl.QtyBase, nl.NetAmountRon, nl.VatAmountRon, nl.DeductiblePct, nl.VatOperationType,
           CASE WHEN nl.NonStockAssetKind > 0 THEN ISNULL(nl.CostAdjustmentRon, 0) ELSE 0 END AS AssetRestRon
    FROM purch.SupplierInvoiceLine AS nl
    JOIN purch.SupplierInvoice AS n ON n.Id = nl.InvoiceId
    WHERE nl.SourceDocumentType = 'Purchasing.SupplierInvoice' AND nl.SourceLineId = @InvoiceLineId
      AND n.CompanyId = @CompanyId AND n.DocKind = 3 AND n.IsInternalReversal = 0 AND n.[Status] IN (1, 2, 3);
