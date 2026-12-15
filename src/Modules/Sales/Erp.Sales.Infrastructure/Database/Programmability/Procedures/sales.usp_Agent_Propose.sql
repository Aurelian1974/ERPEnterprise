CREATE OR ALTER PROCEDURE sales.usp_Agent_Propose
    @CompanyId       int,
    @PartnerId       int,
    @DeliveryPointId int = NULL,
    @UserId          int = NULL,
    @OnDate          date
AS
BEGIN
    -- Agentul propus pe un document nou (02.03, V1 3.7), in ordine: utilizatorul care creeaza documentul, daca e agent activ si are clientul in
    -- portofoliu (direct, prin zona sau prin grupa) -> principalul clientului -> principalul zonei punctului de livrare (sau a clientului), urcand
    -- in arbore -> principalul grupei comerciale -> nimic. Inlocuitorul din perioada lui preia documentul (HandledByAgentId), titularul ramane agentul.
    -- Source: 0 nimic · 1 utilizatorul · 2 clientul · 3 zona · 4 grupa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @ZoneId int = (SELECT SalesZoneId FROM sales.CustomerDeliveryPoint WHERE Id = @DeliveryPointId AND CompanyId = @CompanyId AND PartnerId = @PartnerId);
    DECLARE @GroupId int;
    SELECT @ZoneId = COALESCE(@ZoneId, SalesZoneId), @GroupId = CustomerGroupId FROM sales.CustomerTerms WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId;

    -- Zona si stramosii ei, cu distanta (0 = zona insasi).
    DECLARE @Zones TABLE (ZoneId int PRIMARY KEY, Distance int);
    WITH Up AS (
        SELECT Id, ParentZoneId, 0 AS Distance FROM sales.SalesZone WHERE Id = @ZoneId AND CompanyId = @CompanyId
        UNION ALL
        SELECT z.Id, z.ParentZoneId, u.Distance + 1 FROM sales.SalesZone AS z JOIN Up AS u ON z.Id = u.ParentZoneId WHERE u.Distance < 5
    )
    INSERT INTO @Zones SELECT Id, Distance FROM Up;

    -- Randurile valabile la data documentului, ale agentilor activi in perioada lor.
    DECLARE @Rows TABLE (AgentId int, PartnerId int NULL, SalesZoneId int NULL, CustomerGroupId int NULL, IsPrimary bit, HandledBy int NULL);
    INSERT INTO @Rows
    SELECT f.AgentId, f.PartnerId, f.SalesZoneId, f.CustomerGroupId, f.IsPrimary,
           CASE WHEN f.SubstituteAgentId IS NOT NULL AND @OnDate BETWEEN f.SubstituteFrom AND f.SubstituteTo THEN f.SubstituteAgentId END
    FROM sales.AgentPortfolio AS f
    JOIN sales.SalesAgent AS a ON a.Id = f.AgentId AND a.IsActive = 1 AND a.ValidFrom <= @OnDate AND (a.ValidTo IS NULL OR a.ValidTo >= @OnDate)
    WHERE f.CompanyId = @CompanyId AND f.ValidFrom <= @OnDate AND (f.ValidTo IS NULL OR f.ValidTo >= @OnDate)
      AND (f.PartnerId = @PartnerId OR f.SalesZoneId IN (SELECT ZoneId FROM @Zones) OR f.CustomerGroupId = @GroupId);

    DECLARE @UserAgentId int = (
        SELECT a.Id FROM sales.SalesAgent AS a
        WHERE a.CompanyId = @CompanyId AND a.UserId = @UserId AND a.IsActive = 1 AND a.ValidFrom <= @OnDate AND (a.ValidTo IS NULL OR a.ValidTo >= @OnDate));

    IF @UserAgentId IS NOT NULL AND EXISTS (SELECT 1 FROM @Rows WHERE AgentId = @UserAgentId)
    BEGIN
        SELECT @UserAgentId AS AgentId, CAST(NULL AS int) AS HandledByAgentId, CAST(1 AS tinyint) AS Source;
        RETURN;
    END;

    SELECT TOP (1) AgentId, HandledByAgentId, Source
    FROM (
        SELECT AgentId, HandledBy AS HandledByAgentId, CAST(2 AS tinyint) AS Source, 0 AS Distance FROM @Rows WHERE IsPrimary = 1 AND PartnerId = @PartnerId
        UNION ALL
        SELECT r.AgentId, r.HandledBy, CAST(3 AS tinyint), z.Distance FROM @Rows AS r JOIN @Zones AS z ON z.ZoneId = r.SalesZoneId WHERE r.IsPrimary = 1
        UNION ALL
        SELECT AgentId, HandledBy, CAST(4 AS tinyint), 0 FROM @Rows WHERE IsPrimary = 1 AND CustomerGroupId = @GroupId
        UNION ALL
        SELECT NULL, NULL, CAST(0 AS tinyint), 0
    ) AS p
    ORDER BY CASE WHEN Source = 0 THEN 9 ELSE Source END, Distance;
END;
