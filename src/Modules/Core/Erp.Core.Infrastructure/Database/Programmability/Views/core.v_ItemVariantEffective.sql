CREATE OR ALTER VIEW core.v_ItemVariantEffective
AS
-- Varianta efectiva a variantei implicite (fara axe) a fiecarui articol unit (02.01, 3.6 punctul 7; N5.7): varianta implicita a articolului efectiv
-- (capatul lantului MergedIntoId). Variantele cu axe ale celui unit nu au pereche si nu au rand; ca la unificare (N5.5), numai varianta implicita
-- trece pe cea a pastratului. Pentru rapoartele pe varianta: COALESCE(e.EffectiveItemVariantId, x.ItemVariantId) cu LEFT JOIN (NUCLEU §7, lista
-- inchisa D1). Lantul e calculat aici, nu prin core.v_ItemEffective, ca vederea sa nu depinda de ordinea crearii.
WITH Chain AS (
    SELECT Id AS ItemId, MergedIntoId AS EffectiveItemId, 0 AS Depth FROM core.Item WHERE MergedIntoId IS NOT NULL
    UNION ALL
    SELECT c.ItemId, x.MergedIntoId, c.Depth + 1
    FROM Chain AS c JOIN core.Item AS x ON x.Id = c.EffectiveItemId
    WHERE x.MergedIntoId IS NOT NULL AND c.Depth < 50)
SELECT mv.Id AS ItemVariantId, kv.Id AS EffectiveItemVariantId
FROM Chain AS c
JOIN core.Item AS r ON r.Id = c.EffectiveItemId AND r.MergedIntoId IS NULL
JOIN core.ItemVariant AS mv ON mv.ItemId = c.ItemId AND mv.Axis1ValueId IS NULL
JOIN core.ItemVariant AS kv ON kv.ItemId = c.EffectiveItemId AND kv.Axis1ValueId IS NULL;
