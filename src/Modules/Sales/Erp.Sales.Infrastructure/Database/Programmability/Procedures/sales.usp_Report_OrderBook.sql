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
    -- Impartirile (valoare x rest / cantitate): deimpartitul e adus la decimal(15,4) x decimal(16,6), ca raportul sa ajunga la functia de rotunjire
    -- cu 10 zecimale, nu cu 6 (R112, G98); o valoare care nu incape in tipul ingust (TRY_CAST da NULL) se calculeaza ca inainte, fara eroarea 8115.
    -- Suma rapoartelor e adusa la decimal(27,10) inaintea inmultirii cu cursul (decimal(18,8)): produsul ajunge la functie cu 10 zecimale.

    WITH x AS (
        SELECT s.SalesOrderId, s.LineId, s.OpenQtyBase, ISNULL(s.PromisedDate, s.RequestedDate) AS DueDate
        FROM sales.fn_SalesOrderOpenSchedule(@CompanyId) AS s
        WHERE s.OpenQtyBase > 0
    )
    SELECT o.Id AS OrderId, o.Number, o.DocDate, o.PartnerId, p.Name AS PartnerName, a.Name AS AgentName, COUNT(DISTINCT x.LineId) AS OpenLines,
           CAST((SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(CAST(SUM(ISNULL(TRY_CAST(l.NetAmount AS decimal(15,4)) * TRY_CAST(x.OpenQtyBase AS decimal(16,6)) / l.QtyBase, l.NetAmount * x.OpenQtyBase / l.QtyBase)) AS decimal(27,10)) * CAST(o.ExchangeRate AS decimal(18,8)), @AmountDecimals, @RoundingMode) AS rnd) AS decimal(19,2)) AS OpenAmountRon, MIN(x.DueDate) AS NextDate,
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
