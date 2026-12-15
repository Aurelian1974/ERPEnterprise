CREATE OR ALTER PROCEDURE fa.usp_AssetCount_Result
    @CompanyId  int,
    @Id         bigint
AS
BEGIN
    -- Rezultatul inventarului pe conturi, pentru registrul-inventar al Finantelor (02.15 M7 3.4, 6 IAssetCountResultQuery; pasul M7.3): pe contul
    -- de imobilizare al grupei, valoarea contabila a mijloacelor fixe din instantaneu si valoarea de inventar (a celor gasite sau confirmate
    -- documentar, plus valoarea justa a plusurilor de mijloace fixe); denumirea contului o pune Finantele. Numai inventarul validat sau inchis.
    -- Sesiunea 5, T4: componentele urmeaza bunul principal, pe contul grupei lor: valoarea de inventar cand principalul e gasit sau confirmat,
    -- 0 cand lipseste (iesirea include componentele); deprecierea hotarata pe principal nu le schimba.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT Status FROM fa.AssetCount WHERE Id = @Id AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 65015, N'Inventarul nu există în firma curentă.', 1;
    IF @Status NOT IN (3, 4)
        THROW 65850, N'Rezultatul pe conturi există numai pentru inventarul validat sau închis.', 1;

    SELECT x.AccountCode, SUM(x.BookValue) AS BookValue, SUM(x.InventoryValue) AS InventoryValue
    FROM (
        SELECT g.AssetAccountCode AS AccountCode, l.BookValue,
               CASE WHEN l.ScannedAt IS NULL AND (r.ResolutionKind IS NULL OR r.ResolutionKind NOT IN (9, 11)) THEN 0
                    WHEN dep.FairValue IS NOT NULL AND dep.FairValue < l.BookValue THEN dep.FairValue
                    ELSE l.BookValue END AS InventoryValue
        FROM fa.AssetCountLine AS l
        JOIN fa.Asset AS a ON a.Id = l.AssetId
        JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
        OUTER APPLY (SELECT TOP (1) rr.ResolutionKind FROM fa.AssetCountResolution AS rr
                     WHERE rr.AssetCountLineId = l.Id AND rr.DifferenceKind IN (1, 6)) AS r
        OUTER APPLY (SELECT TOP (1) rr.FairValue FROM fa.AssetCountResolution AS rr
                     WHERE rr.AssetCountLineId = l.Id AND rr.DifferenceKind = 4 AND rr.ResolutionKind = 5) AS dep
        WHERE l.AssetCountId = @Id AND l.LineKind = 1
        UNION ALL
        SELECT g.AssetAccountCode, k.BookValue,
               CASE WHEN l.ScannedAt IS NULL AND (r.ResolutionKind IS NULL OR r.ResolutionKind NOT IN (9, 11)) THEN 0 ELSE k.BookValue END
        FROM fa.AssetCountLine AS l
        JOIN fa.AssetCount AS c ON c.Id = l.AssetCountId
        CROSS APPLY fa.tvf_AssetComponentsAt(l.AssetId, c.CountDate) AS k
        JOIN fa.AssetGroup AS g ON g.Id = k.AssetGroupId
        OUTER APPLY (SELECT TOP (1) rr.ResolutionKind FROM fa.AssetCountResolution AS rr
                     WHERE rr.AssetCountLineId = l.Id AND rr.DifferenceKind IN (1, 6)) AS r
        WHERE l.AssetCountId = @Id AND l.LineKind = 1
        UNION ALL
        SELECT g.AssetAccountCode, 0, r.FairValue
        FROM fa.AssetCountResolution AS r
        JOIN fa.AssetGroup AS g ON g.Id = r.AssetGroupId
        WHERE r.AssetCountId = @Id AND r.DifferenceKind = 5 AND r.ResolutionKind = 3 AND g.Nature <> 5
    ) AS x
    GROUP BY x.AccountCode
    ORDER BY x.AccountCode;
END;
