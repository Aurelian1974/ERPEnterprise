CREATE OR ALTER PROCEDURE core.usp_Outbox_Retry
    @UserId int,
    @Ids    core.BigIdList READONLY,
    @All    bit = 0
AS
BEGIN
    -- SP-25, exceptie: ecran pe mai multe firme: firmele vin din drepturile actorului (@ActorId, core.fn_UserCompanies), nu dintr-o singura firma.
    -- Reluarea mesajelor esuate definitiv din monitorul de integrari (02.01, 4.5; macheta 07i): starea redevine „in asteptare”, cu
    -- incercarile de la zero si livrarea imediata; procesatorul le ia la urmatorul lot. Acelasi EventId: consumatorii care l-au procesat deja
    -- (core.InboxProcessed) nu ruleaza din nou. @All = 1: toate esuatele vizibile; altfel cele din @Ids. Vizibilitatea ca in usp_Outbox_Summary.
    -- 50090 daca nu s-a reluat niciun mesaj (nu exista, nu e vizibil sau nu mai e esuat). Intoarce numarul mesajelor reluate.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    CREATE TABLE #Companies (Id int NOT NULL PRIMARY KEY);
    INSERT INTO #Companies (Id) SELECT f.CompanyId FROM core.fn_UserCompanies(@UserId, N'Core.Integration.Monitor') AS f;
    DECLARE @AllCompanies bit = CASE WHEN EXISTS (SELECT 1 FROM core.Company AS c WHERE NOT EXISTS (SELECT 1 FROM #Companies AS x WHERE x.Id = c.Id))
                                     THEN 0 ELSE 1 END;

    UPDATE o
    SET Status = 0, Attempts = 0, NextAttemptAt = NULL
    FROM core.Outbox AS o WITH (UPDLOCK, ROWLOCK)
    WHERE o.Status = 2
      AND (@All = 1 OR o.Id IN (SELECT i.Id FROM @Ids AS i))
      AND (o.CompanyId IN (SELECT x.Id FROM #Companies AS x) OR (o.CompanyId IS NULL AND @AllCompanies = 1));

    DECLARE @Retried int = @@ROWCOUNT;
    IF @Retried = 0
        THROW 50090, N'Niciun mesaj eșuat de reluat: mesajele alese nu mai sunt eșuate sau nu sunt vizibile.', 1;

    SELECT @Retried AS Retried;
END;
