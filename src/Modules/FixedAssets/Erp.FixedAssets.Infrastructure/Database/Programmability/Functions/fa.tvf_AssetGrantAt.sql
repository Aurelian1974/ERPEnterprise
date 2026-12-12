CREATE OR ALTER FUNCTION fa.tvf_AssetGrantAt (@CompanyId int, @AtDate date)
RETURNS TABLE
AS
-- Restul de reluat pe 7584 (4751, 4752, 4753, 4754, 4758) al fiecarei fise la o data, pentru InvestmentSupport din D406 active (raspunsul 14 al contabilului, plan 5.1):
-- aceleasi surse ca fa.tvf_AssetGrant, limitate la data: jurnalul intrarii pana la luna datei (stornarea scrie randuri cu semn opus), restructurarile
-- si iesirile validate cu data documentului pana la ea, liniile GRANT_RELEASE ale AML validate pana la luna ei. Un document stornat dupa data nu mai
-- intra (starea lui nu mai e 3), aproximare acceptata pentru declaratia anuala.
RETURN
    SELECT g.AssetId,
           CAST(SUM(g.Amount) AS decimal(19,2)) - ISNULL(MAX(r.Released), 0) - ISNULL(MAX(d.Released), 0) - ISNULL(MAX(o.Released), 0) AS Remaining
    FROM (
        SELECT l.AssetId, CAST(SUM(l.GrossDelta) AS decimal(19,2)) AS Amount
        FROM fa.AssetIntake AS i
        JOIN core.TransactionType AS t ON t.Id = i.TransactionTypeId
        JOIN fa.AssetLedger AS l ON l.DocumentType = 'FixedAssets.AssetIntake' AND l.DocumentId = i.Id AND l.BookCode = 'BOOK' AND l.PeriodDate <= @AtDate
        WHERE i.CompanyId = @CompanyId AND t.Behavior IN ('Intake.Donation', 'Intake.CountSurplus')
        GROUP BY l.AssetId
        HAVING SUM(l.GrossDelta) > 0
        UNION ALL
        SELECT x.ToAssetId, SUM(x.Amount)
        FROM fa.AssetGrantTransfer AS x
        JOIN fa.AssetRestructure AS s ON s.Id = x.AssetRestructureId AND s.Status = 3 AND s.DocumentDate <= @AtDate
        WHERE s.CompanyId = @CompanyId
        GROUP BY x.ToAssetId
        UNION ALL
        SELECT sb.AssetId, SUM(sb.Amount)
        FROM fa.AssetSubsidy AS sb
        WHERE sb.CompanyId = @CompanyId AND sb.GrantDate <= @AtDate
        GROUP BY sb.AssetId
    ) AS g
    OUTER APPLY (
        SELECT SUM(rl.Amount) AS Released
        FROM fa.DepreciationRunLine AS rl
        JOIN fa.DepreciationRun AS r ON r.Id = rl.DepreciationRunId
        WHERE rl.AssetId = g.AssetId AND rl.LineKind = 'GRANT_RELEASE' AND r.Status = 3 AND r.PeriodMonth <= @AtDate
    ) AS r
    OUTER APPLY (
        SELECT SUM(k.GrantRelease) AS Released
        FROM fa.AssetDisposalLine AS dl
        JOIN fa.AssetDisposal AS x ON x.Id = dl.AssetDisposalId
        JOIN fa.AssetDisposalLineBook AS k ON k.AssetDisposalLineId = dl.Id AND k.BookCode = 'BOOK'
        WHERE dl.AssetId = g.AssetId AND x.Status = 3 AND x.DocumentDate <= @AtDate
    ) AS d
    OUTER APPLY (
        SELECT SUM(x.Amount) AS Released
        FROM fa.AssetGrantTransfer AS x
        JOIN fa.AssetRestructure AS s ON s.Id = x.AssetRestructureId AND s.Status = 3 AND s.DocumentDate <= @AtDate
        WHERE x.FromAssetId = g.AssetId
    ) AS o
    GROUP BY g.AssetId;
