CREATE OR ALTER PROCEDURE sales.usp_Report_SalesMargin
    @CompanyId int,
    @From      date,
    @To        date,
    @GroupBy   tinyint,
    @AgentId   int = NULL,
    @Team      bit = 0
AS
BEGIN
    -- Vanzari si marja (02.03, V7 4.1, 10): vanzarea neta, costul si marja din faptul de vanzare, pe lunile dintre @From si @To, grupate dupa
    -- 1 agent · 2 client · 3 grupa de articole · 4 articol · 5 canal · 6 zona · 7 luna. ProvisionalCostRon e costul de la validare (explicatia marjei);
    -- FinalRows numara randurile definitive. @AgentId restrange la vanzarile agentului, cu @Team si la ale echipei lui (vizibilitatea datelor).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @FromMonth date = DATEFROMPARTS(YEAR(@From), MONTH(@From), 1), @ToMonth date = DATEFROMPARTS(YEAR(@To), MONTH(@To), 1);

    SELECT k.KeyId, MAX(k.Name) AS Name, SUM(f.QtyBase) AS QtyBase, SUM(f.NetAmountRon) AS NetAmountRon, SUM(f.CostAmountRon) AS CostAmountRon,
           SUM(f.ProvisionalCostRon) AS ProvisionalCostRon, SUM(f.CollectedAmountRon) AS CollectedAmountRon, COUNT(*) AS RowsCount,
           SUM(CASE WHEN f.IsFinal = 1 THEN 1 ELSE 0 END) AS FinalRows, COUNT(DISTINCT f.PartnerId) AS Customers
    FROM sales.SalesFactLine AS f
    LEFT JOIN sales.SalesAgent AS a ON a.Id = f.AgentId
    LEFT JOIN core.Partner AS p ON p.Id = f.PartnerId
    LEFT JOIN core.ItemGroup AS g ON g.Id = f.ItemGroupId
    LEFT JOIN core.Item AS it ON it.Id = f.ItemId
    LEFT JOIN sales.SalesChannel AS ch ON ch.Id = f.SalesChannelId
    LEFT JOIN sales.SalesZone AS z ON z.Id = f.SalesZoneId
    CROSS APPLY (SELECT CASE @GroupBy WHEN 1 THEN f.AgentId WHEN 2 THEN f.PartnerId WHEN 3 THEN f.ItemGroupId WHEN 4 THEN f.ItemId WHEN 5 THEN f.SalesChannelId
                                      WHEN 6 THEN f.SalesZoneId ELSE YEAR(f.PeriodMonth) * 100 + MONTH(f.PeriodMonth) END AS KeyId,
                        CASE @GroupBy WHEN 1 THEN a.Name WHEN 2 THEN p.Name WHEN 3 THEN g.Name WHEN 4 THEN it.Name WHEN 5 THEN ch.Name WHEN 6 THEN z.Name
                                      ELSE CONVERT(nvarchar(7), f.PeriodMonth, 126) END AS Name) AS k
    WHERE f.CompanyId = @CompanyId AND f.PeriodMonth BETWEEN @FromMonth AND @ToMonth AND (@AgentId IS NULL OR f.AgentId = @AgentId OR (@Team = 1 AND f.AgentId IN (SELECT ta.Id FROM sales.SalesAgent AS ta WHERE ta.ManagerAgentId = @AgentId)))
    GROUP BY k.KeyId
    ORDER BY SUM(f.NetAmountRon) DESC;

    -- Explicatia diferentei de marja: corectiile de cost ale randurilor perioadei, pe felul ajustarii.
    SELECT c.AdjustmentKind, SUM(c.AmountRon) AS AmountRon, COUNT(*) AS Changes
    FROM sales.SalesFactCostChange AS c JOIN sales.SalesFactLine AS f ON f.Id = c.FactLineId
    WHERE f.CompanyId = @CompanyId AND f.PeriodMonth BETWEEN @FromMonth AND @ToMonth AND (@AgentId IS NULL OR f.AgentId = @AgentId OR (@Team = 1 AND f.AgentId IN (SELECT ta.Id FROM sales.SalesAgent AS ta WHERE ta.ManagerAgentId = @AgentId)))
    GROUP BY c.AdjustmentKind
    ORDER BY c.AdjustmentKind;
END;
GO
