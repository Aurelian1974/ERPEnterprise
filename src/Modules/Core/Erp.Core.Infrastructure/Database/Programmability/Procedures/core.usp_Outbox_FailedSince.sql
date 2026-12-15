CREATE OR ALTER PROCEDURE core.usp_Outbox_FailedSince
    @Since datetime2(3)
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem: prelucreaza dupa Id randurile tuturor firmelor.
    -- Mesajele outbox esuate definitiv (starea 2) de la data data (02.01, 4.5 si 4.7: notificare catre administratori).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT o.Id, o.EventType, o.Attempts
    FROM core.Outbox AS o
    WHERE o.Status = 2 AND o.OccurredAt >= @Since
    ORDER BY o.Id;
END;
