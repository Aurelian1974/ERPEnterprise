CREATE OR ALTER PROCEDURE core.usp_InstallationLicense_Usage
AS
BEGIN
    -- Ce consuma instalarea din limitele licentei (Configurare › Licenta, macheta 07j): utilizatorii activi, numarati ca la
    -- limita din core.usp_User_Save (fara conturile de sistem), si firmele active.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT (SELECT COUNT(*) FROM core.[User] WHERE IsActive = 1 AND IsSystem = 0) AS ActiveUsers,
           (SELECT COUNT(*) FROM core.Company WHERE IsActive = 1) AS ActiveCompanies;
END;
