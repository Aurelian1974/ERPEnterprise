CREATE OR ALTER PROCEDURE core.usp_Outbox_Get
    @UserId int,
    @Id     bigint
AS
BEGIN
    -- SP-25, exceptie: ecran pe mai multe firme: firmele vin din drepturile actorului (@ActorId, core.fn_UserCompanies), nu dintr-o singura firma.
    -- Detaliul unui mesaj din monitorul de integrari (02.01, 4.5; macheta 07i): continutul, ultima eroare si consumatorii care l-au procesat
    -- deja (core.InboxProcessed; la reluare nu ruleaza din nou). Fara rand = mesajul nu exista sau nu e vizibil utilizatorului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    CREATE TABLE #Companies (Id int NOT NULL PRIMARY KEY);
    INSERT INTO #Companies (Id) SELECT f.CompanyId FROM core.fn_UserCompanies(@UserId, N'Core.Integration.Monitor') AS f;
    DECLARE @AllCompanies bit = CASE WHEN EXISTS (SELECT 1 FROM core.Company AS c WHERE NOT EXISTS (SELECT 1 FROM #Companies AS x WHERE x.Id = c.Id))
                                     THEN 0 ELSE 1 END;

    DECLARE @EventId uniqueidentifier;
    SELECT @EventId = o.EventId
    FROM core.Outbox AS o
    WHERE o.Id = @Id AND (o.CompanyId IN (SELECT x.Id FROM #Companies AS x) OR (o.CompanyId IS NULL AND @AllCompanies = 1));

    SELECT o.Id, o.EventId, o.EventType, o.EventVersion, o.CompanyId, c.Name AS CompanyName, o.CorrelationId, o.OccurredAt, o.CreatedAt,
           o.Status, o.Attempts, o.NextAttemptAt, o.ProcessedAt, o.LastError, o.Payload
    FROM core.Outbox AS o
    LEFT JOIN core.Company AS c ON c.Id = o.CompanyId
    WHERE o.Id = @Id AND @EventId IS NOT NULL;

    SELECT i.Consumer, i.ProcessedAt
    FROM core.InboxProcessed AS i
    WHERE i.EventId = @EventId
    ORDER BY i.ProcessedAt, i.Consumer;
END;
