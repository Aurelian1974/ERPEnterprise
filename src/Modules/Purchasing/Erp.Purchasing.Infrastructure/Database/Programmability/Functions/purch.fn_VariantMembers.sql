CREATE OR ALTER FUNCTION purch.fn_VariantMembers (@ItemVariantId int)
RETURNS TABLE
AS
-- Variantele aceluiasi articol dupa unificare (SP-24, NUCLEU §7; 02.01, 3.6 punctul 7; R315): varianta data si, cand e cea implicita (fara axe), variantele implicite ale
-- tuturor articolelor din grupul ei (core.fn_ItemMembers). Documentele validate raman pe articolul vechi (purch.usp_Item_Merge), deci cautarea marfii lor trece pe aici.
-- SameBase = 1: aceeasi unitate de baza, deci cantitatile de baza se pot compara si prelua; 0: numai existenta marfii are inteles.
RETURN
    SELECT @ItemVariantId AS ItemVariantId, CAST(1 AS bit) AS SameBase
    UNION ALL
    SELECT mv.Id, CAST(CASE WHEN m.BaseUomId = i.BaseUomId THEN 1 ELSE 0 END AS bit)
    FROM core.ItemVariant AS v
    JOIN core.Item AS i ON i.Id = v.ItemId
    CROSS APPLY core.fn_ItemMembers(v.ItemId) AS g
    JOIN core.Item AS m ON m.Id = g.ItemId
    JOIN core.ItemVariant AS mv ON mv.ItemId = m.Id AND mv.Axis1ValueId IS NULL
    WHERE v.Id = @ItemVariantId AND v.Axis1ValueId IS NULL AND mv.Id <> v.Id;
