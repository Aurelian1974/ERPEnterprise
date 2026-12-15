CREATE OR ALTER PROCEDURE fa.usp_AssetLabel_Renewals
    @CompanyId     int,
    @AssetCountId  bigint = NULL
AS
BEGIN
    -- Coada etichetelor de reinnoit (02.15 M7 4.3; pasul M7.7a): mijloacele fixe gasite la un inventar neanulat cu eticheta deteriorata (linia marcata
    -- LabelRenewal), fara o eticheta tiparita dupa momentul scanarii (fa.AssetLabelPrint). Optional numai pentru un inventar. Plan 5.1, E9b: si obiectele
    -- de inventar (pozitia in folosinta, codul din lista), scoase din coada de o eticheta tiparita dupa scanare (fa.InUseLabelPrint).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT x.AssetCountId, x.CountNumber, x.LineId, x.AssetId, x.InventoryNumber, x.Name, x.LocationName, x.ScannedAt, x.InUseRecordId
    FROM (
        SELECT c.Id AS AssetCountId, c.Number AS CountNumber, l.Id AS LineId, a.Id AS AssetId, ISNULL(a.InventoryNumber, l.LabelCode) AS InventoryNumber,
               a.Name, loc.Name AS LocationName, l.ScannedAt, CAST(NULL AS bigint) AS InUseRecordId, a.InventoryNumberKey AS SortKey
        FROM fa.AssetCountLine AS l
        JOIN fa.AssetCount AS c ON c.Id = l.AssetCountId
        JOIN fa.Asset AS a ON a.Id = l.AssetId
        LEFT JOIN core.Location AS loc ON loc.Id = ISNULL(l.FoundLocationId, l.ExpectedLocationId)
        WHERE c.CompanyId = @CompanyId AND c.Status <> 9 AND l.LineKind = 1 AND l.LabelRenewal = 1 AND l.ScannedAt IS NOT NULL
          AND (@AssetCountId IS NULL OR c.Id = @AssetCountId)
          AND NOT EXISTS (SELECT 1 FROM fa.AssetLabelPrint AS p WHERE p.AssetId = l.AssetId AND p.PrintedAt >= l.ScannedAt)
        UNION ALL
        SELECT c.Id, c.Number, l.Id, NULL, l.LabelCode, l.Name, loc.Name, l.ScannedAt, l.InUseRecordId, l.LabelCodeKey
        FROM fa.AssetCountLine AS l
        JOIN fa.AssetCount AS c ON c.Id = l.AssetCountId
        LEFT JOIN core.Location AS loc ON loc.Id = ISNULL(l.FoundLocationId, l.ExpectedLocationId)
        WHERE c.CompanyId = @CompanyId AND c.Status <> 9 AND l.LineKind = 2 AND l.InUseRecordId IS NOT NULL AND l.LabelRenewal = 1
          AND l.ScannedAt IS NOT NULL AND (@AssetCountId IS NULL OR c.Id = @AssetCountId)
          AND NOT EXISTS (SELECT 1 FROM fa.InUseLabelPrint AS p WHERE p.InUseRecordId = l.InUseRecordId AND p.PrintedAt >= l.ScannedAt)
    ) AS x
    ORDER BY x.AssetCountId DESC, x.SortKey;
END;
