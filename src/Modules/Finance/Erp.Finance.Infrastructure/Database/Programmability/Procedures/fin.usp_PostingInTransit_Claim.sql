CREATE OR ALTER PROCEDURE fin.usp_PostingInTransit_Claim
    @CompanyId   int,
    @EventTypes  nvarchar(max),
    @Consumer    nvarchar(200),
    @Take        int
AS
BEGIN
    -- „Contează acum” (C2 4.1): evenimentele firmei inca netratate de consumatorul contabil, in ordinea aparitiei, notate in
    -- core.InboxProcessed pe numele consumatorului, in tranzactia comenzii. Worker-ul le sare apoi (idempotenta consumatorului, 02.01 4.5);
    -- ceilalti consumatori ai aceluiasi eveniment le primesc normal. @EventTypes = JSON cu numele complete ale tipurilor contate de Finante.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Picked TABLE (EventId uniqueidentifier PRIMARY KEY, EventType nvarchar(200), Payload nvarchar(max), OccurredAt datetime2(3));
    INSERT INTO @Picked
    SELECT TOP (@Take) o.EventId, o.EventType, o.Payload, o.OccurredAt
    FROM core.Outbox AS o
    WHERE o.CompanyId = @CompanyId AND o.ProcessedAt IS NULL
      AND o.EventType IN (SELECT [value] FROM OPENJSON(@EventTypes))
      AND NOT EXISTS (SELECT 1 FROM core.InboxProcessed AS i WITH (UPDLOCK, HOLDLOCK) WHERE i.EventId = o.EventId AND i.Consumer = @Consumer)
    ORDER BY o.Id;

    INSERT INTO core.InboxProcessed (EventId, Consumer)
    SELECT EventId, @Consumer FROM @Picked;

    SELECT EventId, EventType, Payload FROM @Picked ORDER BY OccurredAt;
END;
