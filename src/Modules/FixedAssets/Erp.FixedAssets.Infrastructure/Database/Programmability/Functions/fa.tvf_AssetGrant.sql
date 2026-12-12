CREATE OR ALTER FUNCTION fa.tvf_AssetGrant (@CompanyId int)
RETURNS TABLE
AS
-- Soldul de reluat la venituri al fiselor intrate prin donatie (MFI-DON, 4753) sau plus la inventar (MFI-PLS, 4754), pasul M7.8: valoarea BOOK pusa
-- de intrarile validate (jurnalul intrarii; stornarea il anuleaza), minus liniile GRANT_RELEASE ale fiselor AML validate si reluarea la iesirile
-- validate. Operation = codul operatiei intrarii, folosit de contare pentru contul de debit (DONATION -> 4753, COUNT_SURPLUS -> 4754).
RETURN
    SELECT g.AssetId, g.Operation, g.Amount,
           g.Amount - ISNULL(r.Released, 0) - ISNULL(d.Released, 0) AS Remaining
    FROM (
        SELECT l.AssetId, MIN(CASE t.Behavior WHEN 'Intake.Donation' THEN 'DONATION' ELSE 'COUNT_SURPLUS' END) AS Operation,
               CAST(SUM(l.GrossDelta) AS decimal(19,2)) AS Amount
        FROM fa.AssetIntake AS i
        JOIN core.TransactionType AS t ON t.Id = i.TransactionTypeId
        JOIN fa.AssetLedger AS l ON l.DocumentType = 'FixedAssets.AssetIntake' AND l.DocumentId = i.Id AND l.BookCode = 'BOOK'
        WHERE i.CompanyId = @CompanyId AND t.Behavior IN ('Intake.Donation', 'Intake.CountSurplus')
        GROUP BY l.AssetId
        HAVING SUM(l.GrossDelta) > 0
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
    ) AS d;
