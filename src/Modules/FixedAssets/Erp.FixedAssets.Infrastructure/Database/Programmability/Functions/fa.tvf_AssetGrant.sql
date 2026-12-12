CREATE OR ALTER FUNCTION fa.tvf_AssetGrant (@CompanyId int)
RETURNS TABLE
AS
-- Soldul de reluat la venituri al fiselor intrate prin donatie (MFI-DON, 4753) sau plus la inventar (MFI-PLS, 4754), pasul M7.8: valoarea BOOK pusa
-- de intrarile validate (jurnalul intrarii; stornarea il anuleaza) si restul primit la compunere sau descompunere (fa.AssetGrantTransfer, documente
-- validate), minus liniile GRANT_RELEASE ale fiselor AML validate, reluarea la iesirile validate si restul dat mai departe la compunere. Operation =
-- codul operatiei, folosit de contare pentru contul de debit (DONATION -> 4753, COUNT_SURPLUS -> 4754, SUBSIDY_4751/4752/4758 -> subventia trecuta pe
-- fisa, fa.AssetSubsidy, raspunsul 14); la surse amestecate, cel mai mic cod.
RETURN
    SELECT g.AssetId, MIN(g.Operation) AS Operation, CAST(SUM(g.Amount) AS decimal(19,2)) AS Amount,
           CAST(SUM(g.Amount) AS decimal(19,2)) - ISNULL(MAX(r.Released), 0) - ISNULL(MAX(d.Released), 0) - ISNULL(MAX(o.Released), 0) AS Remaining
    FROM (
        SELECT l.AssetId, MIN(CASE t.Behavior WHEN 'Intake.Donation' THEN 'DONATION' ELSE 'COUNT_SURPLUS' END) AS Operation,
               CAST(SUM(l.GrossDelta) AS decimal(19,2)) AS Amount
        FROM fa.AssetIntake AS i
        JOIN core.TransactionType AS t ON t.Id = i.TransactionTypeId
        JOIN fa.AssetLedger AS l ON l.DocumentType = 'FixedAssets.AssetIntake' AND l.DocumentId = i.Id AND l.BookCode = 'BOOK'
        WHERE i.CompanyId = @CompanyId AND t.Behavior IN ('Intake.Donation', 'Intake.CountSurplus')
        GROUP BY l.AssetId
        HAVING SUM(l.GrossDelta) > 0
        UNION ALL
        SELECT x.ToAssetId, MIN(x.Operation), SUM(x.Amount)
        FROM fa.AssetGrantTransfer AS x
        JOIN fa.AssetRestructure AS s ON s.Id = x.AssetRestructureId AND s.Status = 3
        WHERE s.CompanyId = @CompanyId
        GROUP BY x.ToAssetId
        UNION ALL
        SELECT sb.AssetId, MIN(CONCAT('SUBSIDY_', sb.SubsidyAccount)), SUM(sb.Amount)
        FROM fa.AssetSubsidy AS sb
        WHERE sb.CompanyId = @CompanyId
        GROUP BY sb.AssetId
    ) AS g
    OUTER APPLY (
        SELECT SUM(rl.Amount) AS Released
        FROM fa.DepreciationRunLine AS rl
        JOIN fa.DepreciationRun AS r ON r.Id = rl.DepreciationRunId
        WHERE rl.AssetId = g.AssetId AND rl.LineKind = 'GRANT_RELEASE' AND r.Status = 3
    ) AS r
    OUTER APPLY (
        SELECT SUM(k.GrantRelease) AS Released
        FROM fa.AssetDisposalLine AS dl
        JOIN fa.AssetDisposal AS x ON x.Id = dl.AssetDisposalId
        JOIN fa.AssetDisposalLineBook AS k ON k.AssetDisposalLineId = dl.Id AND k.BookCode = 'BOOK'
        WHERE dl.AssetId = g.AssetId AND x.Status = 3
    ) AS d
    OUTER APPLY (
        SELECT SUM(x.Amount) AS Released
        FROM fa.AssetGrantTransfer AS x
        JOIN fa.AssetRestructure AS s ON s.Id = x.AssetRestructureId AND s.Status = 3
        WHERE x.FromAssetId = g.AssetId
    ) AS o
    GROUP BY g.AssetId;
