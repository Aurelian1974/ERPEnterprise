CREATE OR ALTER VIEW fa.vw_TaxDepreciationDifferences
AS
-- Amortizarea contabila si fiscala pe fisa si luna de referinta (02.15 M3 3.6; pasul M3.7), din jurnalul de valori (net de stornari), cu parametrii
-- fiscali ai grupei: plafonul lunar al amortizarii fiscale deductibile pe bun (FiscalDepreciationCap, de exemplu 1.500 lei la autoturismele M1, art. 28
-- alin. 14 Cod fiscal) si cota nedeductibila (NonDeductibleShare). Partea deductibila se calculeaza in aplicatie, cu rotunjirea firmei (SQL nu rotunjeste).
-- Vedere publicata pentru Raportare (SQL-05), versiunea 1.
SELECT a.CompanyId, l.AssetId, a.AssetGroupId, l.PeriodDate AS PeriodMonth,
       SUM(CASE WHEN l.BookCode = 'BOOK' THEN l.DepreciationDelta ELSE 0 END) AS BookAmount,
       SUM(CASE WHEN l.BookCode = 'TAX' THEN l.DepreciationDelta ELSE 0 END) AS TaxAmount,
       g.FiscalDepreciationCap AS MonthlyCap, g.NonDeductibleShare
FROM fa.AssetLedger AS l
JOIN fa.Asset AS a ON a.Id = l.AssetId
JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
WHERE l.MovementType = 'DEPRECIATION' AND l.BookCode IN ('BOOK', 'TAX')
GROUP BY a.CompanyId, l.AssetId, a.AssetGroupId, l.PeriodDate, g.FiscalDepreciationCap, g.NonDeductibleShare;
