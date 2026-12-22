CREATE OR ALTER PROCEDURE sales.usp_Report_OrderBook
    @CompanyId int,
    @AgentId   int = NULL,
    @Team      bit = 0
AS
BEGIN
    -- Comenzile deschise (02.03, V7 10, order book): comenzile confirmate cu rest nelivrat (sales.fn_SalesOrderOpenSchedule), valoarea ramasa fara TVA in lei
    -- (valoarea liniei × rest / cantitate × cursul comenzii), cea mai apropiata data promisa (sau ceruta) si blocajele de credit si de avans.
    -- @AgentId restrange la comenzile agentului, cu @Team si la ale echipei lui.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);

    WITH x AS (
        SELECT s.SalesOrderId, s.LineId, s.OpenQtyBase, ISNULL(s.PromisedDate, s.RequestedDate) AS DueDate
        FROM sales.fn_SalesOrderOpenSchedule(@CompanyId) AS s
        WHERE s.OpenQtyBase > 0
    )
    SELECT o.Id AS OrderId, o.Number, o.DocDate, o.PartnerId, p.Name AS PartnerName, a.Name AS AgentName, COUNT(DISTINCT x.LineId) AS OpenLines,
           CAST((SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(CAST(SUM(l.NetAmount * x.OpenQtyBase / l.QtyBase) AS decimal(19,6)) * CAST(o.ExchangeRate AS decimal(18,8)), @AmountDecimals, @RoundingMode) AS rnd) AS decimal(19,2)) AS OpenAmountRon, MIN(x.DueDate) AS NextDate,
           o.CreditHold, o.AdvanceHold
    FROM x
    JOIN sales.SalesOrder AS o ON o.Id = x.SalesOrderId
    JOIN sales.SalesOrderLine AS l ON l.Id = x.LineId
    JOIN core.Partner AS p ON p.Id = o.PartnerId
    LEFT JOIN sales.SalesAgent AS a ON a.Id = o.SalesAgentId
    WHERE l.QtyBase > 0 AND (@AgentId IS NULL OR o.SalesAgentId = @AgentId OR (@Team = 1 AND o.SalesAgentId IN (SELECT ta.Id FROM sales.SalesAgent AS ta WHERE ta.ManagerAgentId = @AgentId)))
    GROUP BY o.Id, o.Number, o.DocDate, o.PartnerId, p.Name, a.Name, o.ExchangeRate, o.CreditHold, o.AdvanceHold
    ORDER BY MIN(x.DueDate), o.Id;
END;
