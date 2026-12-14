CREATE OR ALTER PROCEDURE core.usp_LoginEvent_Purge
    @Before datetime2(3),
    @Take   int
AS
BEGIN
    -- Retentia (02.01, 4.9): un lot din jurnalul de autentificari mai vechi de @Before (durata din Retention.Policy, implicit un an,
    -- care se poate doar prelungi). Foloseste IX_LoginEvent_OccurredAt.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DELETE TOP (@Take) FROM core.LoginEvent WHERE OccurredAt < @Before;
    SELECT @@ROWCOUNT AS Deleted;
END;
