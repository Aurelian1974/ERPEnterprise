CREATE OR ALTER VIEW core.v_PartnerEffective
AS
-- Partenerul efectiv al fiecarei inregistrari unite (02.01, 3.6 punctul 7; N5.6): PartnerId = cea unita, EffectivePartnerId = capatul lantului
-- MergedIntoId (cea neunita). Numai inregistrarile unite au rand; pentru celelalte, efectivul e chiar ea:
-- COALESCE(e.EffectivePartnerId, x.PartnerId) cu LEFT JOIN. Pentru listele si rapoartele grupate pe partenerul efectiv (NUCLEU §7, lista inchisa D1).
WITH Chain AS (
    SELECT Id AS PartnerId, MergedIntoId AS EffectivePartnerId, 0 AS Depth FROM core.[Partner] WHERE MergedIntoId IS NOT NULL
    UNION ALL
    SELECT c.PartnerId, x.MergedIntoId, c.Depth + 1
    FROM Chain AS c JOIN core.[Partner] AS x ON x.Id = c.EffectivePartnerId
    WHERE x.MergedIntoId IS NOT NULL AND c.Depth < 50)
SELECT c.PartnerId, c.EffectivePartnerId
FROM Chain AS c
JOIN core.[Partner] AS r ON r.Id = c.EffectivePartnerId AND r.MergedIntoId IS NULL;
