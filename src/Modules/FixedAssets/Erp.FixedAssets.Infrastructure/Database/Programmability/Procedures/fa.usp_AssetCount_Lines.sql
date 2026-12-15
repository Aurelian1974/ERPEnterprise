CREATE OR ALTER PROCEDURE fa.usp_AssetCount_Lines
    @CompanyId   int,
    @Id          bigint,
    @LocationId  int = NULL,
    @LineKind    tinyint = NULL
AS
BEGIN
    -- Liniile inventarului (02.15 M7 3.1, 3.4; pasul M7.1): lista asteptata pe locatie si fel, cu U/M, valoarea contabila si constatarea; sursa
    -- ecranului m7-01 si a listelor de inventariere tiparite (Cod 14-3-12/b). Pentru bunurile tertilor: proprietarul si contractul (actul de predare).
    -- Pasul 5.1: valoarea justa si motivul deprecierii hotarate de comisie (rezolvarea Depreciere a diferentei de stare), pentru coloanele listei.
    -- Sesiunea 5, T4: al doilea rezultat = componentele bunurilor principale (fise cu parinte) la data inventarului, afisate informativ sub linia
    -- lor, fara scanare proprie.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT l.Id, l.LineKind, l.AssetId, l.InUseRecordId, l.ThirdPartyAssetId, l.LabelCode, l.Name,
           CASE l.LineKind WHEN 2 THEN u.Code ELSE N'buc' END AS UomCode,
           l.ExpectedLocationId, loc.Name AS ExpectedLocationName, l.ExpectedEmployeeId,
           CASE WHEN e.Id IS NULL THEN NULL ELSE CONCAT(e.LastName, N' ', e.FirstName) END AS ExpectedEmployeeName,
           l.ExpectedQuantity, l.BookValue, l.CheckMode, l.IsConserved, l.FoundQuantity, l.FoundLocationId, fl.Name AS FoundLocationName,
           l.Condition, l.LabelRenewal, l.ScannedAt,
           p.Name AS OwnerName, t.ContractNumber, t.ContractStart, d.FairValue AS ImpairedValue, d.Reason AS ImpairmentReason
    FROM fa.AssetCountLine AS l
    JOIN fa.AssetCount AS c ON c.Id = l.AssetCountId AND c.CompanyId = @CompanyId
    LEFT JOIN core.Location AS loc ON loc.Id = l.ExpectedLocationId
    LEFT JOIN core.Location AS fl ON fl.Id = l.FoundLocationId
    LEFT JOIN core.Employee AS e ON e.Id = l.ExpectedEmployeeId
    LEFT JOIN fa.InUseRecord AS r ON r.Id = l.InUseRecordId
    LEFT JOIN core.Item AS i ON i.Id = r.ItemId
    LEFT JOIN core.UnitOfMeasure AS u ON u.Id = i.BaseUomId
    LEFT JOIN fa.ThirdPartyAsset AS t ON t.Id = l.ThirdPartyAssetId
    LEFT JOIN core.Partner AS p ON p.Id = t.OwnerPartnerId
    OUTER APPLY (SELECT TOP (1) x.FairValue, x.Reason FROM fa.AssetCountResolution AS x
                 WHERE x.AssetCountLineId = l.Id AND x.ResolutionKind = 5 ORDER BY x.Id DESC) AS d
    WHERE l.AssetCountId = @Id
      AND (@LocationId IS NULL OR l.ExpectedLocationId = @LocationId)
      AND (@LineKind IS NULL OR l.LineKind = @LineKind)
    ORDER BY loc.Name, l.LineKind, l.LabelCodeKey, l.Id;

    SELECT l.Id AS LineId, k.AssetId, k.InventoryNumber, k.Name, k.BookValue
    FROM fa.AssetCountLine AS l
    JOIN fa.AssetCount AS c ON c.Id = l.AssetCountId AND c.CompanyId = @CompanyId
    CROSS APPLY fa.tvf_AssetComponentsAt(l.AssetId, c.CountDate) AS k
    WHERE l.AssetCountId = @Id AND l.LineKind = 1
      AND (@LocationId IS NULL OR l.ExpectedLocationId = @LocationId)
      AND (@LineKind IS NULL OR l.LineKind = @LineKind)
    ORDER BY l.Id, k.InventoryNumber, k.AssetId;
END;
