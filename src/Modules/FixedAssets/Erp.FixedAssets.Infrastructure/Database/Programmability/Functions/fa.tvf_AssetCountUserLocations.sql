CREATE OR ALTER FUNCTION fa.tvf_AssetCountUserLocations (@AssetCountId bigint, @EmployeeId int)
RETURNS TABLE
AS
-- Locatiile in care angajatul scaneaza la inventarul dat (02.15 M7 3.1, „comisiile pe locatii”; pasul M7.2): cele ale comisiilor pe locatii din care
-- face parte si, ca membru al comisiei centrale, toate locatiile perimetrului (perimetrul complet = toate locatiile active ale firmei). Comisia
-- intoarsa e cea pe locatie, daca exista, altfel cea centrala.
RETURN
    SELECT x.LocationId, x.CommitteeId, x.CommitteeNo, x.CommitteeName
    FROM (
        SELECT l.LocationId, c.Id AS CommitteeId, c.CommitteeNo, c.Name AS CommitteeName,
               ROW_NUMBER() OVER (PARTITION BY l.LocationId ORDER BY c.IsCentral, c.CommitteeNo) AS Rn
        FROM fa.AssetCountCommittee AS c
        JOIN fa.AssetCountCommitteeMember AS m ON m.CommitteeId = c.Id AND m.EmployeeId = @EmployeeId
        CROSS APPLY (
            SELECT cl.LocationId FROM fa.AssetCountCommitteeLocation AS cl WHERE cl.CommitteeId = c.Id AND c.IsCentral = 0
            UNION
            SELECT pl.LocationId FROM fa.AssetCountLocation AS pl WHERE pl.AssetCountId = c.AssetCountId AND c.IsCentral = 1
            UNION
            SELECT loc.Id FROM fa.AssetCount AS a JOIN core.Location AS loc ON loc.CompanyId = a.CompanyId AND loc.IsActive = 1
            WHERE a.Id = c.AssetCountId AND c.IsCentral = 1 AND NOT EXISTS (SELECT 1 FROM fa.AssetCountLocation AS pl WHERE pl.AssetCountId = a.Id)
        ) AS l
        WHERE c.AssetCountId = @AssetCountId
    ) AS x
    WHERE x.Rn = 1;
