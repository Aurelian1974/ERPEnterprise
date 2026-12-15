CREATE OR ALTER PROCEDURE intg.usp_IntegrationSettings_Get
AS
BEGIN
    -- Setarile Integrarilor (02.14, 7), randul unic al instalarii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT s.CallsPerMinute, s.AccessRefreshDays, s.ReauthorizeAlertDays, s.MaxAttempts, s.JavaPath, s.DukIntegratorFolder, s.DukTimeoutSeconds, s.RowVersion
    FROM intg.IntegrationSettings AS s
    WHERE s.Id = 1;
END;
