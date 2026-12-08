CREATE OR ALTER PROCEDURE intg.usp_IntegrationSettings_Save
    @CallsPerMinute       int,
    @AccessRefreshDays    int,
    @ReauthorizeAlertDays int,
    @MaxAttempts          int,
    @JavaPath             nvarchar(400) = NULL,
    @DukIntegratorFolder  nvarchar(400) = NULL,
    @DukTimeoutSeconds    int,
    @RowVersion           binary(8),
    @UserId               int
AS
BEGIN
    -- Setarile Integrarilor (02.14, 7; decizia 10: cel mult 1.000 de apeluri pe minut, limita ANAF). 55006 versiune diferita, 55008 valori in afara limitelor.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @CallsPerMinute NOT BETWEEN 1 AND 1000 OR @AccessRefreshDays NOT BETWEEN 1 AND 80 OR @ReauthorizeAlertDays NOT BETWEEN 1 AND 180
        OR @MaxAttempts NOT BETWEEN 1 AND 100 OR @DukTimeoutSeconds NOT BETWEEN 10 AND 600
        THROW 55008, N'Setările integrărilor sunt în afara limitelor permise.', 1;

    UPDATE intg.IntegrationSettings
    SET CallsPerMinute = @CallsPerMinute, AccessRefreshDays = @AccessRefreshDays, ReauthorizeAlertDays = @ReauthorizeAlertDays, MaxAttempts = @MaxAttempts,
        JavaPath = NULLIF(LTRIM(RTRIM(@JavaPath)), N''), DukIntegratorFolder = NULLIF(LTRIM(RTRIM(@DukIntegratorFolder)), N''),
        DukTimeoutSeconds = @DukTimeoutSeconds, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = 1 AND RowVersion = @RowVersion;
    IF @@ROWCOUNT = 0
        THROW 55006, N'Setările integrărilor au fost modificate între timp; reîncărcați pagina.', 1;
END;
