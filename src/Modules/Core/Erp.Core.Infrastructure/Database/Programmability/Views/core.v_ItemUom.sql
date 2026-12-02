CREATE OR ALTER VIEW core.v_ItemUom
AS
-- UM-urile efective ale articolului (02.01, articole): liniile setului de UM al articolului, cu exceptiile lui (core.ItemUom) peste ele.
-- core.ItemUom tine doar exceptiile articolului de la set; un articol fara exceptii foloseste setul lui. Alte module citesc UM-urile
-- articolului numai prin acest view (P1), nu din core.ItemUom sau core.UomSetLine.
SELECT x.ItemId, x.UomId, x.FactorToBase, x.IsDefaultSales, x.IsDefaultPurchase, x.IsDefaultPos
FROM core.ItemUom AS x
UNION ALL
SELECT i.Id, l.UomId, l.FactorToBase, l.IsDefaultSales, l.IsDefaultPurchase, l.IsDefaultPos
FROM core.Item AS i
JOIN core.UomSetLine AS l ON l.UomSetId = i.UomSetId
WHERE NOT EXISTS (SELECT 1 FROM core.ItemUom AS x WHERE x.ItemId = i.Id AND x.UomId = l.UomId);
