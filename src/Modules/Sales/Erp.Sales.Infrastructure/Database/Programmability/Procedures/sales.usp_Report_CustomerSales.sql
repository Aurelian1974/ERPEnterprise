CREATE OR ALTER PROCEDURE sales.usp_Report_CustomerSales
    @CompanyId int,
    @From      date,
    @To        date,
    @AgentId   int = NULL,
    @Team      bit = 0
AS
BEGIN
    -- Vanzarea neta si costul pe client din faptul de vanzare (02.03, V7 10, clientii ABC), pe facturile si notele de credit dintre @From si @To.
    -- Clasele se stabilesc in aplicatie, dupa pragurile ClassAPct si ClassBPct. @AgentId restrange la vanzarile agentului, cu @Team si la ale echipei lui.
    SET NOCOUNT ON;

    SELECT f.PartnerId, MAX(p.Name) AS PartnerName, SUM(f.NetAmountRon) AS NetAmountRon, SUM(f.CostAmountRon) AS CostAmountRon
    FROM sales.SalesFactLine AS f
    JOIN core.Partner AS p ON p.Id = f.PartnerId
    WHERE f.CompanyId = @CompanyId AND f.DocDate BETWEEN @From AND @To AND (@AgentId IS NULL OR f.AgentId = @AgentId OR (@Team = 1 AND f.AgentId IN (SELECT ta.Id FROM sales.SalesAgent AS ta WHERE ta.ManagerAgentId = @AgentId)))
    GROUP BY f.PartnerId
    ORDER BY SUM(f.NetAmountRon) DESC, f.PartnerId;
END;
