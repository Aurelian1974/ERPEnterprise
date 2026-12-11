CREATE OR ALTER VIEW fa.vw_AssetLedgerFact
AS
-- Vederea publicata a mijloacelor fixe, v1 (02.15 M7 3.5; pasul M7.5; 02.13 BI2 9): un rand pe miscare de valoare din jurnal (fa.AssetLedger), cu firma,
-- fisa, regimul (BOOK contabil, TAX fiscal, IFRS), luna, tipul de operatie, documentul (tip, id, linie), grupa curenta a fisei si deltele de valoare bruta,
-- amortizare, depreciere si rezerva. Citita numai din schema rpt (P1). Coloanele nu se schimba in v1; o coloana noua sau alt sens = v2, vedere noua.
SELECT l.Id AS LedgerId, a.CompanyId, l.AssetId, a.InventoryNumber, a.AssetGroupId, l.BookCode, l.PeriodDate, l.MovementType, l.DocumentType,
       l.DocumentId, l.DocumentLineId, l.GrossDelta, l.DepreciationDelta, l.ImpairmentDelta, l.ReserveDelta, l.CreatedAt
FROM fa.AssetLedger AS l
JOIN fa.Asset AS a ON a.Id = l.AssetId;
GO
