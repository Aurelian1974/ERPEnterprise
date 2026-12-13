CREATE OR ALTER FUNCTION core.fn_ItemBarcode_Resolve (@Barcode varchar(50))
RETURNS TABLE
AS
-- Functie publica (NUCLEU 7, decizia D1; PLAN-NUCLEU N1.2): codul de bare activ al unei variante active, cu articolul, varianta, UM
-- codului (NULL = UM de baza) si factorul ei fata de baza (exceptia articolului peste linia setului; 1 pentru baza). Celelalte module
-- rezolva listele de coduri cu CROSS APPLY peste ea, nu citesc core.ItemBarcode.
RETURN
SELECT b.ItemId, b.VariantId, b.UomId, CAST(COALESCE(x.FactorToBase, l.FactorToBase, 1) AS decimal(19,6)) AS FactorToBase
FROM core.ItemBarcode AS b
JOIN core.ItemVariant AS v ON v.Id = b.VariantId AND v.IsActive = 1
JOIN core.Item AS i ON i.Id = b.ItemId
LEFT JOIN core.ItemUom AS x ON x.ItemId = b.ItemId AND x.UomId = b.UomId
LEFT JOIN core.UomSetLine AS l ON l.UomSetId = i.UomSetId AND l.UomId = b.UomId
WHERE b.Barcode = @Barcode AND b.IsActive = 1;
