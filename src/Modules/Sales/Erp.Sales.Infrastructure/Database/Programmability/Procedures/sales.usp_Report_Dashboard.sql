CREATE OR ALTER PROCEDURE sales.usp_Report_Dashboard
    @CompanyId int,
    @Today     date,
    @AgentId   int = NULL,
    @Team      bit = 0
AS
BEGIN
    -- Tabloul de bord al vanzarilor (02.03, V7 4.1, macheta v7-01): luna curenta fata de luna trecuta, comenzile deschise, facturile restante, seria ultimelor
    -- 12 luni, primii clienti ai lunii (cu aceeasi luna a anului trecut), agentii fata de tinta lunii si vanzarea pe client a ultimelor 12 luni (clasa ABC,
    -- calculata in C#). @AgentId restrange la vanzarile agentului, cu @Team si la ale echipei lui.
    -- Pe partenerul efectiv (N5.7): vanzarile celor unite se aduna la partenerul pastrat (core.v_PartnerEffective).
    -- Facturile restante: sales.fn_OverdueInvoices, aceeasi regula ca pe drumul documentului.
    -- SalesOrder.Status: 3 confirmata. SalesTarget.Measure: 1 vanzarea neta; Dimension: 1 agentul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Month date = DATEFROMPARTS(YEAR(@Today), MONTH(@Today), 1);
    DECLARE @Prev date = DATEADD(MONTH, -1, @Month), @First date = DATEADD(MONTH, -11, @Month);
    DECLARE @Agents TABLE (Id int NOT NULL PRIMARY KEY);
    INSERT INTO @Agents
    SELECT a.Id FROM sales.SalesAgent AS a WHERE a.CompanyId = @CompanyId AND (a.Id = @AgentId OR (@Team = 1 AND a.ManagerAgentId = @AgentId));

    SELECT ISNULL(SUM(CASE WHEN f.PeriodMonth = @Month THEN f.NetAmountRon END), 0) AS MonthNetRon,
           ISNULL(SUM(CASE WHEN f.PeriodMonth = @Month THEN f.CostAmountRon END), 0) AS MonthCostRon,
           ISNULL(SUM(CASE WHEN f.PeriodMonth = @Prev THEN f.NetAmountRon END), 0) AS PrevNetRon,
           ISNULL(SUM(CASE WHEN f.PeriodMonth = @Prev THEN f.CostAmountRon END), 0) AS PrevCostRon,
           COUNT(DISTINCT CASE WHEN f.PeriodMonth = @Month AND f.NetAmountRon > 0 THEN f.PartnerId END) AS MonthCustomers,
           (SELECT COUNT(*) FROM sales.SalesOrder AS o WHERE o.CompanyId = @CompanyId AND o.[Status] = 3
              AND (@AgentId IS NULL OR o.SalesAgentId IN (SELECT Id FROM @Agents))) AS OpenOrders,
           (SELECT ISNULL(SUM(o.NetAmountRon), 0) FROM sales.SalesOrder AS o WHERE o.CompanyId = @CompanyId AND o.[Status] = 3
              AND (@AgentId IS NULL OR o.SalesAgentId IN (SELECT Id FROM @Agents))) AS OpenOrdersRon,
           (SELECT COUNT(*) FROM sales.fn_OverdueInvoices(@CompanyId, @Today) AS i
            WHERE @AgentId IS NULL OR i.SalesAgentId IN (SELECT Id FROM @Agents)) AS OverdueInvoices,
           (SELECT TOP (1) t.TargetValue FROM sales.SalesTarget AS t
            WHERE t.CompanyId = @CompanyId AND t.[Year] = YEAR(@Month) AND t.[Month] = MONTH(@Month) AND t.Measure = 1 AND t.Dimension = 1 AND t.DimensionId = @AgentId)
               AS AgentTargetValue,
           (SELECT SUM(t.TargetValue) FROM sales.SalesTarget AS t
            WHERE t.CompanyId = @CompanyId AND t.[Year] = YEAR(@Month) AND t.[Month] = MONTH(@Month) AND t.Measure = 1 AND t.Dimension = 1
              AND (@AgentId IS NULL OR t.DimensionId IN (SELECT Id FROM @Agents))) AS TargetValue
    FROM sales.SalesFactLine AS f
    WHERE f.CompanyId = @CompanyId AND f.PeriodMonth IN (@Month, @Prev) AND (@AgentId IS NULL OR f.AgentId IN (SELECT Id FROM @Agents));

    SELECT f.PeriodMonth, SUM(f.NetAmountRon) AS NetAmountRon, SUM(f.CostAmountRon) AS CostAmountRon
    FROM sales.SalesFactLine AS f
    WHERE f.CompanyId = @CompanyId AND f.PeriodMonth BETWEEN @First AND @Month AND (@AgentId IS NULL OR f.AgentId IN (SELECT Id FROM @Agents))
    GROUP BY f.PeriodMonth ORDER BY f.PeriodMonth;

    DECLARE @LastYear date = DATEADD(YEAR, -1, @Month);
    SELECT TOP (5) x.PartnerId, MAX(p.Name) AS PartnerName, SUM(f.NetAmountRon) AS NetAmountRon, SUM(f.CostAmountRon) AS CostAmountRon,
           (SELECT ISNULL(SUM(y.NetAmountRon), 0) FROM sales.SalesFactLine AS y
            WHERE y.CompanyId = @CompanyId AND y.PeriodMonth = @LastYear AND y.PartnerId IN (SELECT PartnerId FROM core.fn_PartnerMembers(x.PartnerId))
              AND (@AgentId IS NULL OR y.AgentId IN (SELECT Id FROM @Agents))) AS PrevYearNetRon
    FROM sales.SalesFactLine AS f
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = f.PartnerId
    CROSS APPLY (SELECT COALESCE(e.EffectivePartnerId, f.PartnerId) AS PartnerId) AS x
    JOIN core.Partner AS p ON p.Id = x.PartnerId
    WHERE f.CompanyId = @CompanyId AND f.PeriodMonth = @Month AND (@AgentId IS NULL OR f.AgentId IN (SELECT Id FROM @Agents))
    GROUP BY x.PartnerId ORDER BY SUM(f.NetAmountRon) DESC;

    SELECT a.Id AS AgentId, a.Name AS AgentName, ISNULL(m.NetAmountRon, 0) AS NetAmountRon, t.TargetValue
    FROM sales.SalesAgent AS a
    LEFT JOIN (SELECT f.AgentId, SUM(f.NetAmountRon) AS NetAmountRon FROM sales.SalesFactLine AS f
               WHERE f.CompanyId = @CompanyId AND f.PeriodMonth = @Month GROUP BY f.AgentId) AS m ON m.AgentId = a.Id
    LEFT JOIN sales.SalesTarget AS t ON t.CompanyId = @CompanyId AND t.[Year] = YEAR(@Month) AND t.[Month] = MONTH(@Month) AND t.Measure = 1 AND t.Dimension = 1
         AND t.DimensionId = a.Id
    WHERE a.CompanyId = @CompanyId AND (@AgentId IS NULL OR a.Id IN (SELECT Id FROM @Agents)) AND (m.AgentId IS NOT NULL OR t.Id IS NOT NULL)
    ORDER BY ISNULL(m.NetAmountRon, 0) DESC, a.Name;

    SELECT x.PartnerId, MAX(p.Name) AS PartnerName, SUM(f.NetAmountRon) AS NetAmountRon, SUM(f.CostAmountRon) AS CostAmountRon
    FROM sales.SalesFactLine AS f
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = f.PartnerId
    CROSS APPLY (SELECT COALESCE(e.EffectivePartnerId, f.PartnerId) AS PartnerId) AS x
    JOIN core.Partner AS p ON p.Id = x.PartnerId
    WHERE f.CompanyId = @CompanyId AND f.PeriodMonth BETWEEN @First AND @Month AND (@AgentId IS NULL OR f.AgentId IN (SELECT Id FROM @Agents))
    GROUP BY x.PartnerId;
END;
GO
