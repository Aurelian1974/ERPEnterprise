CREATE OR ALTER PROCEDURE fa.usp_MinimumGrossWage_List
    @CompanyId int
AS
BEGIN
    -- Salariul minim brut pe tara, versionat (plan 5.3, punctul 1, D1): plafonul retinerii cu acordul angajatului. Cel mai recent primul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT Id, ValidFrom, Amount, LegalReference
    FROM fa.MinimumGrossWage
    WHERE CompanyId = @CompanyId
    ORDER BY ValidFrom DESC;
END;
