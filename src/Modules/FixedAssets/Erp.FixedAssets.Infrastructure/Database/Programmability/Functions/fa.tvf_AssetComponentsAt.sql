CREATE OR ALTER FUNCTION fa.tvf_AssetComponentsAt (@ParentAssetId bigint, @CountDate date)
RETURNS TABLE
AS
RETURN
    -- Componentele (fise cu parinte) unui mijloc fix la data inventarului (pasul 5.1, sesiunea 5 T4): intrate pana la data si neiesite la ea, cu
    -- valoarea contabila neta BOOK din jurnal dupa aceeasi regula ca fa.tvf_AssetCountSnapshot (amortizarea lunii numai cand data e ultima zi a
    -- lunii). Afisate informativ sub bunul principal in listele de inventariere; valoarea lor intra in totaluri si in rezultatul pe conturi.
    SELECT a.Id AS AssetId, a.InventoryNumber, a.Name, a.AssetGroupId, CAST(ISNULL(v.NetValue, 0) AS decimal(19,2)) AS BookValue
    FROM fa.Asset AS a
    OUTER APPLY (SELECT SUM(l.GrossDelta - l.DepreciationDelta - l.ImpairmentDelta) AS NetValue
                 FROM fa.AssetLedger AS l
                 WHERE l.AssetId = a.Id AND l.BookCode = 'BOOK' AND l.PeriodDate <= @CountDate
                   AND (l.MovementType <> 'DEPRECIATION' OR l.PeriodDate < DATEFROMPARTS(YEAR(@CountDate), MONTH(@CountDate), 1)
                        OR @CountDate = EOMONTH(@CountDate))) AS v
    WHERE a.ParentAssetId = @ParentAssetId
      AND a.Status IN (1, 2, 3, 4, 8)
      AND a.IntakeDate <= @CountDate AND (a.DisposalDate IS NULL OR a.DisposalDate > @CountDate);
