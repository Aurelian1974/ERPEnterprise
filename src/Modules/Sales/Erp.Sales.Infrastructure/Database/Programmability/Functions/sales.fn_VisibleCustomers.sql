CREATE OR ALTER FUNCTION sales.fn_VisibleCustomers (@CompanyId int, @UserId int, @OnDate date)
RETURNS TABLE
AS
RETURN
    -- Clientii pe care ii vede un utilizator cu scop 2 sau 3 (02.03, V1 3.7): ai agentului lui (si ai echipei, la scop 2, pana la 3 niveluri) si ai
    -- titularilor pe care ii inlocuieste azi, prin portofoliu (client, zona cu subzonele ei, grupa) sau prin agentul principal din conditii.
    -- La scop 1 apelantul nu filtreaza. Utilizatorul care nu e agent nu vede niciun client.
    WITH Scope AS (
        SELECT Scope, AgentId FROM sales.fn_UserDataScope(@CompanyId, @UserId)
    ),
    Team AS (
        SELECT s.AgentId AS Id, 1 AS Level FROM Scope AS s WHERE s.AgentId IS NOT NULL
        UNION ALL
        SELECT a.Id, t.Level + 1 FROM sales.SalesAgent AS a JOIN Team AS t ON a.ManagerAgentId = t.Id
        WHERE t.Level < 3 AND (SELECT Scope FROM Scope) = 2
    ),
    Rows AS (
        SELECT f.PartnerId, f.SalesZoneId, f.CustomerGroupId
        FROM sales.AgentPortfolio AS f
        WHERE f.CompanyId = @CompanyId AND f.ValidFrom <= @OnDate AND (f.ValidTo IS NULL OR f.ValidTo >= @OnDate)
          AND (f.AgentId IN (SELECT Id FROM Team)
               OR (f.SubstituteAgentId IN (SELECT Id FROM Team) AND @OnDate BETWEEN f.SubstituteFrom AND f.SubstituteTo))
    ),
    Zones AS (
        SELECT z.Id, 1 AS Level FROM sales.SalesZone AS z WHERE z.Id IN (SELECT SalesZoneId FROM Rows)
        UNION ALL
        SELECT z.Id, p.Level + 1 FROM sales.SalesZone AS z JOIN Zones AS p ON z.ParentZoneId = p.Id WHERE p.Level < 3
    )
    SELECT r.PartnerId FROM Rows AS r WHERE r.PartnerId IS NOT NULL
    UNION
    SELECT t.PartnerId FROM sales.CustomerTerms AS t
    WHERE t.CompanyId = @CompanyId
      AND (t.SalesAgentId IN (SELECT Id FROM Team)
           OR t.SalesZoneId IN (SELECT Id FROM Zones)
           OR t.CustomerGroupId IN (SELECT CustomerGroupId FROM Rows WHERE CustomerGroupId IS NOT NULL));
