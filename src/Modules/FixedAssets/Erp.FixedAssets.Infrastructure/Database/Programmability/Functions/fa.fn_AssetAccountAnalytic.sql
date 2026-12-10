CREATE OR ALTER FUNCTION fa.fn_AssetAccountAnalytic
(
    @CompanyId int,
    @Date      date
)
RETURNS TABLE
AS
RETURN
    -- Analiticul conturilor 21x/28xx/29x al fiecarei fise la o data (02.15 M4 3.1, pasul M4.1b): segmentele dupa setarile firmei, unite cu „.”:
    -- codul locatiei (PlacementAccountAnalytics = 1) sau al punctului de lucru al locatiei (= 2), apoi codul gestiunii (CustodyAccountAnalytics = 1).
    -- Locul e cel valabil la data ceruta; o fisa inca neasezata (intrata inainte de punerea in functiune) ia primul ei loc. Analiticul e NULL
    -- cand setarile nu cer niciun segment sau cand lipseste un segment cerut (Finantele raman atunci pe contul grupei si semnaleaza in coada).
    SELECT a.Id AS AssetId,
           CASE
               WHEN s.PlacementAccountAnalytics = 0 AND s.CustodyAccountAnalytics = 0 THEN NULL
               WHEN s.PlacementAccountAnalytics = 1 AND l.Code IS NULL THEN NULL
               WHEN s.PlacementAccountAnalytics = 2 AND b.Code IS NULL THEN NULL
               WHEN s.CustodyAccountAnalytics = 1 AND c.Code IS NULL THEN NULL
               ELSE CONCAT_WS(N'.', CASE s.PlacementAccountAnalytics WHEN 1 THEN l.Code WHEN 2 THEN b.Code END,
                              CASE WHEN s.CustodyAccountAnalytics = 1 THEN c.Code END)
           END AS AccountAnalytic
    FROM fa.Asset AS a
    JOIN fa.FixedAssetSettings AS s ON s.CompanyId = a.CompanyId
    OUTER APPLY (
        SELECT TOP (1) p.LocationId, p.CustodyId
        FROM fa.AssetPlacement AS p
        WHERE p.AssetId = a.Id
        ORDER BY CASE WHEN p.ValidFrom <= @Date THEN 0 ELSE 1 END,
                 CASE WHEN p.ValidFrom <= @Date THEN p.ValidFrom END DESC, p.ValidFrom) AS p
    LEFT JOIN core.Location AS l ON l.Id = p.LocationId
    LEFT JOIN core.Branch AS b ON b.Id = l.BranchId
    LEFT JOIN fa.AssetCustody AS c ON c.Id = p.CustodyId
    WHERE a.CompanyId = @CompanyId;
