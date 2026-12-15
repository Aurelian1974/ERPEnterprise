CREATE OR ALTER PROCEDURE intg.usp_AnafConnection_Due
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem sau operatie a instalarii: prelucreaza randurile tuturor firmelor.
    -- Conexiunile autorizate si nedezactivate, pentru jobul de reimprospatare (02.14, 4.1 pasul 4), cu firma in contextul careia ruleaza: prima firma
    -- deservita, altfel prima firma activa a instalarii (notificarile cer o firma).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT c.Id, c.Name, c.Status, c.AccessTokenExpiresAt, c.RefreshTokenExpiresAt,
        COALESCE((SELECT MIN(ac.CompanyId) FROM intg.AnafCompany AS ac WHERE ac.ConnectionId = c.Id),
                 (SELECT MIN(co.Id) FROM core.Company AS co WHERE co.IsActive = 1)) AS CompanyId
    FROM intg.AnafConnection AS c
    WHERE c.Status IN (2, 3, 4) AND c.RefreshTokenProtected IS NOT NULL;
END;
