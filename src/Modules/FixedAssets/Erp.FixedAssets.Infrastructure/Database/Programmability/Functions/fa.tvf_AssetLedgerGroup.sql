CREATE OR ALTER FUNCTION fa.tvf_AssetLedgerGroup (@CompanyId int, @BookCode varchar(4), @ToMonth date)
RETURNS TABLE
AS
-- Randurile jurnalului de valori ale firmei pe un regim, pana la luna @ToMonth inclusiv, cu grupa in care era fisa la momentul randului (02.15 M7 3.5;
-- pasul M7.4): RECLASS_OUT ramane in grupa veche si RECLASS_IN in cea noua (din linia reclasificarii); celelalte randuri sunt in grupa veche a primei
-- reclasificari scrise dupa ele, altfel in grupa curenta a fisei. Set-based: reclasificarile sunt putine, deci cautarea merge numai pe ele.
RETURN
    WITH Reclass AS (
        SELECT r.Id, r.AssetId, r.MovementType, vl.OldAssetGroupId, vl.NewAssetGroupId
        FROM fa.AssetLedger AS r
        JOIN fa.Asset AS a ON a.Id = r.AssetId
        JOIN fa.AssetValueChangeLine AS vl ON vl.Id = r.DocumentLineId
        WHERE a.CompanyId = @CompanyId AND r.BookCode = @BookCode AND r.MovementType IN ('RECLASS_OUT', 'RECLASS_IN')
          AND r.DocumentType = 'FixedAssets.AssetValueChange'
    )
    SELECT l.Id, l.AssetId, l.PeriodDate, l.MovementType, l.GrossDelta, l.DepreciationDelta, l.ImpairmentDelta, l.ReserveDelta, l.DocumentType,
           l.DocumentId,
           CASE WHEN self.Id IS NOT NULL THEN CASE WHEN l.MovementType = 'RECLASS_OUT' THEN self.OldAssetGroupId ELSE self.NewAssetGroupId END
                ELSE COALESCE(nxt.OldAssetGroupId, a.AssetGroupId) END AS AssetGroupId
    FROM fa.AssetLedger AS l
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    LEFT JOIN Reclass AS self ON self.Id = l.Id
    OUTER APPLY (SELECT TOP (1) x.OldAssetGroupId FROM Reclass AS x
                 WHERE x.AssetId = l.AssetId AND x.MovementType = 'RECLASS_OUT' AND x.Id > l.Id ORDER BY x.Id) AS nxt
    WHERE a.CompanyId = @CompanyId AND l.BookCode = @BookCode AND l.PeriodDate <= @ToMonth;
