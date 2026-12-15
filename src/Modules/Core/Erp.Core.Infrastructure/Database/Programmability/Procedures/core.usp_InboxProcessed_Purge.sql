CREATE OR ALTER PROCEDURE core.usp_InboxProcessed_Purge
    @Before datetime2(3),
    @Take   int
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem: prelucreaza dupa Id randurile tuturor firmelor.
    -- Retentia (02.01, 4.9): un lot de note inbox mai vechi de @Before, pe aceeasi fereastra ca outbox-ul. Nota unui mesaj care mai exista
    -- nelivrat complet (in asteptare sau esuat) ramane, ca reluarea lui sa nu repete consumatorii care au reusit deja.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DELETE TOP (@Take) i
    FROM core.InboxProcessed AS i
    WHERE i.ProcessedAt < @Before
      AND NOT EXISTS (SELECT 1 FROM core.Outbox AS o WHERE o.EventId = i.EventId AND o.Status <> 1);
    SELECT @@ROWCOUNT AS Deleted;
END;
