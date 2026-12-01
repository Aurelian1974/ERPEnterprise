-- Orice articol are cel putin o varianta (Nucleu, regula 2): articolele create fara variante primesc varianta implicita, cu SKU-ul egal
-- cu codul articolului; fara ea nu apar in cautarea variantelor din documentele de stoc.
INSERT INTO core.ItemVariant (ItemId, Code, Name, ValueKey, IsActive, CreatedBy)
SELECT i.Id, i.Code, i.Name, '', i.IsActive, i.CreatedBy
FROM core.Item AS i
WHERE NOT EXISTS (SELECT 1 FROM core.ItemVariant AS v WHERE v.ItemId = i.Id);
