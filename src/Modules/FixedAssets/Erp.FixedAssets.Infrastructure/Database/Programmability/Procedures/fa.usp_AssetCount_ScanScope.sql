CREATE OR ALTER PROCEDURE fa.usp_AssetCount_ScanScope
    @CompanyId  int,
    @UserId     int
AS
BEGIN
    -- Ce scaneaza utilizatorul (02.15 M7 3.1, 3.2; pasul M7.2): inventarele in desfasurare la care angajatul lui e in comisie, cu locatiile
    -- comisiei si progresul fiecareia (linii asteptate, gasite) si momentul incheierii locatiei (pasul M7.7a). Fara angajat sau fara comisie: lista goala.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @EmployeeId int = (SELECT EmployeeId FROM core.[User] WHERE Id = @UserId);

    SELECT a.Id AS AssetCountId, a.Number, a.CountDate, u.LocationId, loc.Code AS LocationCode, loc.Name AS LocationName, u.CommitteeNo, u.CommitteeName,
           (SELECT COUNT(*) FROM fa.AssetCountLine AS l WHERE l.AssetCountId = a.Id AND l.ExpectedLocationId = u.LocationId) AS Expected,
           (SELECT COUNT(*) FROM fa.AssetCountLine AS l WHERE l.AssetCountId = a.Id AND l.ExpectedLocationId = u.LocationId AND l.ScannedAt IS NOT NULL) AS Found,
           f.FinishedAt
    FROM fa.AssetCount AS a
    CROSS APPLY fa.tvf_AssetCountUserLocations(a.Id, @EmployeeId) AS u
    JOIN core.Location AS loc ON loc.Id = u.LocationId
    LEFT JOIN fa.AssetCountLocationFinish AS f ON f.AssetCountId = a.Id AND f.LocationId = u.LocationId
    WHERE a.CompanyId = @CompanyId AND a.Status = 2 AND @EmployeeId IS NOT NULL
    ORDER BY a.CountDate DESC, a.Id DESC, loc.Code;
END;
