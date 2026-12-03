CREATE OR ALTER PROCEDURE sales.usp_AgentPortfolio_Reassign
    @CompanyId   int,
    @FromAgentId int,
    @ToAgentId   int,
    @OnDate      date,
    @Today       date,
    @ActorId     int
AS
BEGIN
    -- Mutarea portofoliului unui agent la altul de la o data (02.03, V1 3.7, de exemplu la plecarea agentului). Randurile deschise ale titularului
    -- se inchid in ziua dinainte si se copiaza pe noul agent de la data data (istoricul ramane); cele care incep de la data data doar isi schimba agentul.
    -- Agentii sunt ai firmei si diferiti (52018); noul agent are deja un principal suprapus pe aceeasi tinta (52010). Intoarce numarul de randuri mutate.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @FromAgentId = @ToAgentId
       OR NOT EXISTS (SELECT 1 FROM sales.SalesAgent WHERE Id = @FromAgentId AND CompanyId = @CompanyId)
       OR NOT EXISTS (SELECT 1 FROM sales.SalesAgent WHERE Id = @ToAgentId AND CompanyId = @CompanyId AND IsActive = 1)
        THROW 52018, N'Alegeți doi agenți diferiți ai firmei; noul agent trebuie să fie activ.', 1;

    BEGIN TRANSACTION;

    DECLARE @Rows TABLE (Id int PRIMARY KEY, PartnerId int NULL, SalesZoneId int NULL, CustomerGroupId int NULL, IsPrimary bit, StartsLater bit, OldValidTo date NULL);
    INSERT INTO @Rows (Id, PartnerId, SalesZoneId, CustomerGroupId, IsPrimary, StartsLater, OldValidTo)
    SELECT Id, PartnerId, SalesZoneId, CustomerGroupId, IsPrimary, CASE WHEN ValidFrom >= @OnDate THEN 1 ELSE 0 END, ValidTo
    FROM sales.AgentPortfolio WITH (UPDLOCK, HOLDLOCK)
    WHERE CompanyId = @CompanyId AND AgentId = @FromAgentId AND (ValidTo IS NULL OR ValidTo >= @OnDate);

    IF EXISTS (
        SELECT 1 FROM @Rows AS r
        JOIN sales.AgentPortfolio AS f WITH (UPDLOCK, HOLDLOCK)
          ON f.CompanyId = @CompanyId AND f.AgentId = @ToAgentId AND f.IsPrimary = 1 AND r.IsPrimary = 1
         AND (f.PartnerId = r.PartnerId OR f.SalesZoneId = r.SalesZoneId OR f.CustomerGroupId = r.CustomerGroupId)
         AND ISNULL(f.ValidTo, '9999-12-31') >= @OnDate)
        THROW 52010, N'Noul agent este deja principal pe un client, o zonă sau o grupă din portofoliu.', 1;

    UPDATE f SET AgentId = @ToAgentId, SubstituteAgentId = NULLIF(f.SubstituteAgentId, @ToAgentId),
                 SubstituteFrom = CASE WHEN f.SubstituteAgentId = @ToAgentId THEN NULL ELSE f.SubstituteFrom END,
                 SubstituteTo = CASE WHEN f.SubstituteAgentId = @ToAgentId THEN NULL ELSE f.SubstituteTo END,
                 ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    FROM sales.AgentPortfolio AS f JOIN @Rows AS r ON r.Id = f.Id AND r.StartsLater = 1;

    UPDATE f SET ValidTo = DATEADD(day, -1, @OnDate), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    FROM sales.AgentPortfolio AS f JOIN @Rows AS r ON r.Id = f.Id AND r.StartsLater = 0;

    INSERT INTO sales.AgentPortfolio (CompanyId, AgentId, PartnerId, SalesZoneId, CustomerGroupId, IsPrimary, ValidFrom, ValidTo, CreatedBy)
    SELECT @CompanyId, @ToAgentId, f.PartnerId, f.SalesZoneId, f.CustomerGroupId, f.IsPrimary, @OnDate, r.OldValidTo, @ActorId
    FROM sales.AgentPortfolio AS f JOIN @Rows AS r ON r.Id = f.Id AND r.StartsLater = 0;

    DECLARE @PartnerId int;
    DECLARE partners CURSOR LOCAL FAST_FORWARD FOR SELECT DISTINCT PartnerId FROM @Rows WHERE PartnerId IS NOT NULL;
    OPEN partners;
    FETCH NEXT FROM partners INTO @PartnerId;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        EXEC sales.usp_AgentPortfolio_SyncTerms @CompanyId = @CompanyId, @PartnerId = @PartnerId, @Today = @Today, @ActorId = @ActorId;
        FETCH NEXT FROM partners INTO @PartnerId;
    END;
    CLOSE partners;
    DEALLOCATE partners;

    COMMIT TRANSACTION;

    SELECT COUNT(*) FROM @Rows;
END;
