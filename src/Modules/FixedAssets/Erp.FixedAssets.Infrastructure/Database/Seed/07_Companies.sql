-- Activarea modulului pe firmele existente (02.15 M1 4.1 pasul 1; M1-A2): setarile, pragul, seriile si grupele livrate, prin aceeasi procedura ca la
-- FirmaModificata. Idempotent: o firma initializata nu se schimba. Firmele noi se initializeaza de consumatorul evenimentului.
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @CompanyId int = 0;
WHILE 1 = 1
BEGIN
    SET @CompanyId = (SELECT MIN(Id) FROM core.Company WHERE IsActive = 1 AND Id > @CompanyId);
    IF @CompanyId IS NULL
        BREAK;
    EXEC fa.usp_FixedAssetCompany_Ensure @CompanyId = @CompanyId, @UserId = 1;
END;
