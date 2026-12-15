CREATE OR ALTER PROCEDURE fa.usp_AssetCount_Running
    @CompanyId  int,
    @Locations  fa.IntIdList READONLY
AS
BEGIN
    -- Avertismentul pe bonul de miscare si pe transferul de obiecte de inventar (02.15 M7 2, regula 3, decizia 4; pasul M7.1): inventarele in
    -- desfasurare care cuprind una dintre locatiile date (perimetrul complet le cuprinde pe toate). Miscarea nu e blocata.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT c.Id, c.Number, c.CountDate, c.IncludeAssets, c.IncludeInUse
    FROM fa.AssetCount AS c
    WHERE c.CompanyId = @CompanyId AND c.Status = 2
      AND EXISTS (SELECT 1 FROM @Locations)
      AND (NOT EXISTS (SELECT 1 FROM fa.AssetCountLocation WHERE AssetCountId = c.Id)
           OR EXISTS (SELECT 1 FROM fa.AssetCountLocation AS x JOIN @Locations AS l ON l.Id = x.LocationId WHERE x.AssetCountId = c.Id))
    ORDER BY c.CountDate, c.Id;
END;
