CREATE OR ALTER PROCEDURE intg.usp_AnafRequest_Postpone
    @Id            bigint,
    @NextAttemptAt datetime2(3),
    @Error         nvarchar(2000) = NULL
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem: prelucreaza dupa Id randurile tuturor firmelor.
    -- Cererea ramane in starea ei si se reia la @NextAttemptAt (02.14, 4.3): stareMesaj „in prelucrare” sau o eroare tranzitorie la verificarea starii
    -- (fara incercare numarata; @Error NULL sterge eroarea). O cerere in stare finala nu se modifica.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE intg.AnafRequest
    SET NextAttemptAt = @NextAttemptAt, LastError = LEFT(@Error, 2000), ModifiedAt = sysutcdatetime()
    WHERE Id = @Id AND Status IN (1, 2, 5);
END;
