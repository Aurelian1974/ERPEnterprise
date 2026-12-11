CREATE OR ALTER FUNCTION fa.tvf_AssetCountDifferences (@AssetCountId bigint)
RETURNS TABLE
AS
-- Diferentele inventarului (02.15 M7 2 regula 4, 3.3; pasul M7.3), din constatarea liniilor si din scanarile extra. DifferenceKind: 1 lipsa (linia
-- scanabila negasita, sau cantitate gasita mai mica pe pozitia OB) · 2 plus de cantitate pe pozitia OB · 3 gasit in alt loc · 4 stare defect sau
-- nefolosit · 5 extra (eticheta necunoscuta, bun fara eticheta) · 6 verificare documentara neconfirmata. Quantity e cantitatea diferentei.
RETURN
    SELECT l.Id AS AssetCountLineId, CAST(NULL AS bigint) AS AssetCountScanId, d.DifferenceKind, l.LineKind, l.AssetId, l.InUseRecordId,
           l.ThirdPartyAssetId, l.LabelCode, l.Name, l.ExpectedLocationId, l.ExpectedEmployeeId, l.FoundLocationId, l.ExpectedQuantity,
           l.FoundQuantity, d.Quantity, l.BookValue, l.Condition, CAST(NULL AS nvarchar(400)) AS Description
    FROM fa.AssetCountLine AS l
    CROSS APPLY (
        SELECT CAST(1 AS tinyint) AS DifferenceKind, l.ExpectedQuantity - ISNULL(l.FoundQuantity, 0) AS Quantity
        WHERE l.CheckMode = 1 AND ((l.LineKind <> 2 AND l.ScannedAt IS NULL) OR (l.LineKind = 2 AND ISNULL(l.FoundQuantity, 0) < l.ExpectedQuantity))
        UNION ALL
        SELECT CAST(2 AS tinyint), l.FoundQuantity - l.ExpectedQuantity
        WHERE l.LineKind = 2 AND l.FoundQuantity > l.ExpectedQuantity
        UNION ALL
        SELECT CAST(3 AS tinyint), CASE WHEN l.LineKind = 2 AND l.FoundQuantity < l.ExpectedQuantity THEN l.FoundQuantity
                                        WHEN l.LineKind = 2 THEN l.ExpectedQuantity ELSE 1 END
        WHERE l.ScannedAt IS NOT NULL AND l.FoundLocationId IS NOT NULL AND l.ExpectedLocationId IS NOT NULL AND l.FoundLocationId <> l.ExpectedLocationId
          AND ISNULL(l.FoundQuantity, 0) > 0
        UNION ALL
        SELECT CAST(4 AS tinyint), CASE WHEN l.LineKind = 2 THEN ISNULL(l.FoundQuantity, 0) ELSE 1 END
        WHERE l.Condition IN (3, 4) AND ISNULL(l.FoundQuantity, 0) > 0
        UNION ALL
        SELECT CAST(6 AS tinyint), l.ExpectedQuantity
        WHERE l.CheckMode = 2 AND l.ScannedAt IS NULL
    ) AS d
    WHERE l.AssetCountId = @AssetCountId
    UNION ALL
    SELECT NULL, s.Id, CAST(5 AS tinyint), NULL, NULL, NULL, NULL, s.Code, ISNULL(s.Description, s.Code), NULL, NULL, s.LocationId, NULL, s.Quantity,
           ISNULL(s.Quantity, 1), NULL, s.Condition, s.Description
    FROM fa.AssetCountScan AS s
    WHERE s.AssetCountId = @AssetCountId AND s.ResultKind IN (3, 4);
