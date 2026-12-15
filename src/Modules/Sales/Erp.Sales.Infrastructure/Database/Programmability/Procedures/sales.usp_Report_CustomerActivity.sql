CREATE OR ALTER PROCEDURE sales.usp_Report_CustomerActivity
    @CompanyId int,
    @From      date,
    @To        date,
    @AgentId   int = NULL,
    @Team      bit = 0
AS
BEGIN
    -- Clientii inactivi si in scadere (02.03, V7 10): pe fiecare client cu vanzari in perioada sau in aceeasi perioada a anului trecut ori cu comenzi
    -- confirmate, vanzarea neta din perioada si din anul trecut, ultima comanda confirmata si ultima factura (pana la @To). Pragurile InactiveCustomerDays
    -- si DecliningCustomerPct se aplica in aplicatie. @AgentId restrange la vanzarile si comenzile agentului, cu @Team si la ale echipei lui.
    -- Pe partenerul efectiv (N5.7): vanzarile celor unite se aduna la partenerul pastrat (core.v_PartnerEffective).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @PrevFrom date = DATEADD(YEAR, -1, @From), @PrevTo date = DATEADD(YEAR, -1, @To);

    WITH f AS (
        SELECT COALESCE(e.EffectivePartnerId, f.PartnerId) AS PartnerId,
               SUM(CASE WHEN f.DocDate BETWEEN @From AND @To THEN f.NetAmountRon ELSE 0 END) AS NetAmountRon,
               SUM(CASE WHEN f.DocDate BETWEEN @PrevFrom AND @PrevTo THEN f.NetAmountRon ELSE 0 END) AS PrevNetAmountRon,
               MAX(CASE WHEN f.NetAmountRon > 0 THEN f.DocDate END) AS LastInvoiceDate
        FROM sales.SalesFactLine AS f
        LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = f.PartnerId
        WHERE f.CompanyId = @CompanyId AND f.DocDate BETWEEN @PrevFrom AND @To AND (@AgentId IS NULL OR f.AgentId = @AgentId OR (@Team = 1 AND f.AgentId IN (SELECT ta.Id FROM sales.SalesAgent AS ta WHERE ta.ManagerAgentId = @AgentId)))
        GROUP BY COALESCE(e.EffectivePartnerId, f.PartnerId)
    ),
    o AS (
        SELECT COALESCE(e.EffectivePartnerId, o.PartnerId) AS PartnerId, MAX(o.DocDate) AS LastOrderDate
        FROM sales.SalesOrder AS o
        LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = o.PartnerId
        WHERE o.CompanyId = @CompanyId AND o.[Status] IN (3, 4) AND o.DocDate <= @To AND (@AgentId IS NULL OR o.SalesAgentId = @AgentId OR (@Team = 1 AND o.SalesAgentId IN (SELECT ta.Id FROM sales.SalesAgent AS ta WHERE ta.ManagerAgentId = @AgentId)))
        GROUP BY COALESCE(e.EffectivePartnerId, o.PartnerId)
    ),
    c AS (SELECT PartnerId FROM f UNION SELECT PartnerId FROM o)
    SELECT c.PartnerId, p.Name AS PartnerName, o.LastOrderDate, f.LastInvoiceDate, ISNULL(f.NetAmountRon, 0) AS NetAmountRon,
           ISNULL(f.PrevNetAmountRon, 0) AS PrevNetAmountRon
    FROM c
    JOIN core.Partner AS p ON p.Id = c.PartnerId
    LEFT JOIN f ON f.PartnerId = c.PartnerId
    LEFT JOIN o ON o.PartnerId = c.PartnerId
    ORDER BY p.Name, c.PartnerId;
END;
