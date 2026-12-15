CREATE OR ALTER PROCEDURE sales.usp_Report_Targets
    @CompanyId int,
    @Year      smallint,
    @Month     tinyint,
    @AgentId   int = NULL,
    @Team      bit = 0
AS
BEGIN
    -- Realizat fata de tinta (02.03, V7 3.3, 4.1): tintele lunii cu numele elementului si realizatul din faptul de vanzare, cu aceleasi reguli de atribuire
    -- (echipa = agentii cu acelasi sef, plus seful). @AgentId restrange la tintele agentului, cu @Team si la ale echipei lui.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Period date = DATEFROMPARTS(@Year, @Month, 1);

    SELECT t.Id, t.Dimension, t.DimensionId, t.Measure, t.TargetValue, t.ReachedOn,
           CASE t.Dimension WHEN 1 THEN (SELECT x.Name FROM sales.SalesAgent AS x WHERE x.Id = t.DimensionId)
                            WHEN 2 THEN (SELECT x.Name FROM sales.SalesZone AS x WHERE x.Id = t.DimensionId)
                            WHEN 3 THEN (SELECT x.Name FROM sales.SalesAgent AS x WHERE x.Id = t.DimensionId)
                            WHEN 4 THEN (SELECT x.Name FROM core.ItemGroup AS x WHERE x.Id = t.DimensionId)
                            WHEN 5 THEN (SELECT x.Name FROM sales.SalesChannel AS x WHERE x.Id = t.DimensionId)
                            ELSE (SELECT x.Name FROM core.Partner AS x WHERE x.Id = t.DimensionId) END AS Name,
           ISNULL(CASE t.Measure WHEN 1 THEN r.Net WHEN 2 THEN r.Margin WHEN 3 THEN r.Qty ELSE r.Customers END, 0) AS Realized
    FROM sales.SalesTarget AS t
    OUTER APPLY (SELECT SUM(f.NetAmountRon) AS Net, SUM(f.MarginAmountRon) AS Margin, SUM(f.QtyBase) AS Qty,
                        CONVERT(decimal(19,4), COUNT(DISTINCT CASE WHEN f.NetAmountRon > 0 THEN f.PartnerId END)) AS Customers
                 FROM sales.SalesFactLine AS f
                 WHERE f.CompanyId = @CompanyId AND f.PeriodMonth = @Period
                   AND ((t.Dimension = 1 AND f.AgentId = t.DimensionId) OR (t.Dimension = 2 AND f.SalesZoneId = t.DimensionId)
                        OR (t.Dimension = 3 AND (f.AgentId = t.DimensionId OR f.AgentId IN (SELECT a.Id FROM sales.SalesAgent AS a WHERE a.ManagerAgentId = t.DimensionId)))
                        OR (t.Dimension = 4 AND f.ItemGroupId = t.DimensionId) OR (t.Dimension = 5 AND f.SalesChannelId = t.DimensionId)
                        OR (t.Dimension = 6 AND f.PartnerId = t.DimensionId))) AS r
    WHERE t.CompanyId = @CompanyId AND t.[Year] = @Year AND t.[Month] = @Month AND (@AgentId IS NULL OR (t.Dimension = 1 AND (t.DimensionId = @AgentId OR (@Team = 1 AND t.DimensionId IN (SELECT ta.Id FROM sales.SalesAgent AS ta WHERE ta.ManagerAgentId = @AgentId)))))
    ORDER BY t.Dimension, Name, t.Measure;
END;
GO
