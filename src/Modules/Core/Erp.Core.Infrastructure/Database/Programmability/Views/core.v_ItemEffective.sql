CREATE OR ALTER VIEW core.v_ItemEffective
AS
-- Articolul efectiv al fiecarei inregistrari unite (02.01, 3.6 punctul 7; N5.6): ItemId = cea unita, EffectiveItemId = capatul lantului
-- MergedIntoId (cea neunita). Numai inregistrarile unite au rand; pentru celelalte, efectivul e chiar ea:
-- COALESCE(e.EffectiveItemId, x.ItemId) cu LEFT JOIN. Pentru listele si rapoartele grupate pe articolul efectiv (NUCLEU §7, lista inchisa D1).
WITH Chain AS (
    SELECT Id AS ItemId, MergedIntoId AS EffectiveItemId, 0 AS Depth FROM core.[Item] WHERE MergedIntoId IS NOT NULL
    UNION ALL
    SELECT c.ItemId, x.MergedIntoId, c.Depth + 1
    FROM Chain AS c JOIN core.[Item] AS x ON x.Id = c.EffectiveItemId
    WHERE x.MergedIntoId IS NOT NULL AND c.Depth < 50)
SELECT c.ItemId, c.EffectiveItemId
FROM Chain AS c
JOIN core.[Item] AS r ON r.Id = c.EffectiveItemId AND r.MergedIntoId IS NULL;
