CREATE OR ALTER PROCEDURE core.usp_DocumentLine_Reopen
    @UserId             int,
    @SourceDocumentType varchar(40),
    @SourceLineId       bigint,
    @ConsumptionGroup   varchar(20)
AS
BEGIN
    -- SP-25, exceptie: serviciul comun al legaturilor dintre documente; apelantul (modulul documentului sursa) a citit documentul pe firma lui.
    -- Redeschiderea unei linii sursa inchise manual (02.01, 3.6.2): cantitatea inchisa redevine disponibila. Fara inchidere deschisa, nimic.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE core.DocumentLineClosure
    SET ReopenedAt = SYSUTCDATETIME(), ReopenedBy = @UserId
    WHERE SourceDocumentType = @SourceDocumentType AND SourceLineId = @SourceLineId AND ConsumptionGroup = @ConsumptionGroup
      AND ReopenedAt IS NULL;
    DECLARE @Count int = @@ROWCOUNT;

    SELECT @Count AS ReopenedCount;
END;
