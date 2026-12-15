CREATE OR ALTER PROCEDURE core.usp_Outbox_Purge
    @Before datetime2(3),
    @Take   int
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem: prelucreaza dupa Id randurile tuturor firmelor.
    -- Retentia (02.01, 4.9): un lot de mesaje outbox procesate inainte de @Before. Cele in asteptare si cele esuate definitiv raman (monitorul
    -- de integrari, reluarea). Jobul apeleaza procedura in tranzactii scurte, pana cand lotul iese mai mic decat @Take.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DELETE TOP (@Take) FROM core.Outbox WHERE Status = 1 AND ProcessedAt < @Before;
    SELECT @@ROWCOUNT AS Deleted;
END;
