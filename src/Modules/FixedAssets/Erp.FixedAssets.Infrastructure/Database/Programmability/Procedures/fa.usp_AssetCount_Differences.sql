CREATE OR ALTER PROCEDURE fa.usp_AssetCount_Differences
    @CompanyId  int,
    @Id         bigint
AS
BEGIN
    -- Diferentele inventarului cu rezolvarile lor (02.15 M7 3.3; pasul M7.3; ecranul m7-03): bunul, locul asteptat si cel constatat, persoana,
    -- cantitatea si valoarea contabila a liniei, rezolvarea (imputarea, valoarea justa, grupa, motivul) si documentul generat cu numarul si starea.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM fa.AssetCount WHERE Id = @Id AND CompanyId = @CompanyId)
        THROW 65015, N'Inventarul nu există în firma curentă.', 1;

    SELECT d.AssetCountLineId, d.AssetCountScanId, d.DifferenceKind, d.LineKind, d.AssetId, d.InUseRecordId, d.ThirdPartyAssetId, d.LabelCode, d.Name,
           d.ExpectedLocationId, el.Name AS ExpectedLocationName, d.FoundLocationId, fl.Name AS FoundLocationName, d.ExpectedEmployeeId,
           NULLIF(LTRIM(CONCAT(e.FirstName, N' ', e.LastName)), N'') AS ExpectedEmployeeName, d.ExpectedQuantity, d.FoundQuantity, d.Quantity,
           d.BookValue, d.Condition, r.Id AS ResolutionId, r.ResolutionKind, r.ChargeEmployeeId,
           NULLIF(LTRIM(CONCAT(ce.FirstName, N' ', ce.LastName)), N'') AS ChargeEmployeeName, r.ChargeAmount, r.FairValue, r.AssetGroupId, r.Reason,
           r.DocumentType, r.DocumentId, doc.Number AS DocumentNumber, doc.IsValidated AS DocumentValidated
    FROM fa.tvf_AssetCountDifferences(@Id) AS d
    LEFT JOIN fa.AssetCountResolution AS r ON r.AssetCountId = @Id
        AND ((d.AssetCountLineId IS NOT NULL AND r.AssetCountLineId = d.AssetCountLineId AND r.DifferenceKind = d.DifferenceKind)
          OR (d.AssetCountScanId IS NOT NULL AND r.AssetCountScanId = d.AssetCountScanId))
    LEFT JOIN core.Location AS el ON el.Id = d.ExpectedLocationId
    LEFT JOIN core.Location AS fl ON fl.Id = d.FoundLocationId
    LEFT JOIN core.Employee AS e ON e.Id = d.ExpectedEmployeeId
    LEFT JOIN core.Employee AS ce ON ce.Id = r.ChargeEmployeeId
    OUTER APPLY fa.tvf_AssetCountDocument(r.DocumentType, r.DocumentId) AS doc
    ORDER BY d.DifferenceKind, ISNULL(d.LineKind, 9), d.LabelCode, d.AssetCountScanId;
END;
