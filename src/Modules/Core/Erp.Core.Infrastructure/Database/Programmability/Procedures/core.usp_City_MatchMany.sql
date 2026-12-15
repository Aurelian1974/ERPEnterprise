CREATE OR ALTER PROCEDURE core.usp_City_MatchMany
    @Cities core.CityMatchList READONLY
AS
BEGIN
    -- Localitatile unui import (D5, N1.10) legate de SIRUTA dupa nume, ca la salvare (fn_CityMatch): SirutaCode si numele oficial
    -- cand numele e unic in judet; altfel NULL, cu propunerile din judet (JSON) pentru raportul de import.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT i.CountyCode, i.City, m.SirutaCode, m.Name,
           CASE WHEN m.SirutaCode IS NULL THEN
               (SELECT p.SirutaCode, p.Name
                FROM core.fn_CityProposals(i.CountyCode, i.City) AS p
                ORDER BY p.[Rank], p.Distance, p.Name
                FOR JSON PATH) END AS Proposals
    FROM @Cities AS i
    OUTER APPLY core.fn_CityMatch(i.CountyCode, i.City) AS m;
END;
