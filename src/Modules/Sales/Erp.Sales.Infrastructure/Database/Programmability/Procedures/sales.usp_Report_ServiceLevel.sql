CREATE OR ALTER PROCEDURE sales.usp_Report_ServiceLevel
    @CompanyId int,
    @From      date,
    @To        date,
    @AgentId   int = NULL,
    @Team      bit = 0
AS
BEGIN
    -- Nivelul de servire (02.03, V7 3.5, 4.3): totalurile perioadei (linii, la timp si complete, la timp, complete, promis = cerut, cantitati) si
    -- vanzarile pierdute pe motiv si pe articol, apoi clientii cu cele mai multe linii (OTIF si umplerea pe client, macheta v7-05). @AgentId restrange la comenzile agentului, cu @Team si la ale echipei lui.
    -- Pe partenerul si varianta efective (N5.7): ale celor unite se aduna la cele pastrate (core.v_PartnerEffective, core.v_ItemVariantEffective).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT COUNT(*) AS Lines, ISNULL(SUM(CASE WHEN s.IsOnTime = 1 AND s.IsComplete = 1 THEN 1 ELSE 0 END), 0) AS Otif,
           ISNULL(SUM(CASE WHEN s.IsOnTime = 1 THEN 1 ELSE 0 END), 0) AS OnTime, ISNULL(SUM(CASE WHEN s.IsComplete = 1 THEN 1 ELSE 0 END), 0) AS Complete,
           ISNULL(SUM(CASE WHEN s.RequestedDate = s.PromisedDate THEN 1 ELSE 0 END), 0) AS PromisedAsRequested,
           ISNULL(SUM(s.ConfirmedQty), 0) AS ConfirmedQty, ISNULL(SUM(CASE WHEN s.DeliveredQty > s.ConfirmedQty THEN s.ConfirmedQty ELSE s.DeliveredQty END), 0) AS DeliveredQty,
           ISNULL(SUM(s.LostAmountRon), 0) AS LostAmountRon
    FROM sales.OrderLineService AS s
    WHERE s.CompanyId = @CompanyId AND s.PromisedDate BETWEEN @From AND @To AND (@AgentId IS NULL OR s.AgentId = @AgentId OR (@Team = 1 AND s.AgentId IN (SELECT ta.Id FROM sales.SalesAgent AS ta WHERE ta.ManagerAgentId = @AgentId)));

    SELECT s.LostReasonId AS ReasonId, r.Code AS ReasonCode, r.Name AS ReasonName, v.Id AS ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName,
           COUNT(*) AS Lines, SUM(s.LostQty) AS LostQty, SUM(s.LostAmountRon) AS LostAmountRon
    FROM sales.OrderLineService AS s
    LEFT JOIN core.v_ItemVariantEffective AS ve ON ve.ItemVariantId = s.ItemVariantId
    JOIN core.ItemVariant AS v ON v.Id = COALESCE(ve.EffectiveItemVariantId, s.ItemVariantId)
    LEFT JOIN sales.ReasonCode AS r ON r.Id = s.LostReasonId
    WHERE s.CompanyId = @CompanyId AND s.PromisedDate BETWEEN @From AND @To AND s.LostQty > 0 AND (@AgentId IS NULL OR s.AgentId = @AgentId OR (@Team = 1 AND s.AgentId IN (SELECT ta.Id FROM sales.SalesAgent AS ta WHERE ta.ManagerAgentId = @AgentId)))
    GROUP BY s.LostReasonId, r.Code, r.Name, v.Id, v.Code, v.Name
    ORDER BY SUM(s.LostAmountRon) DESC;

    SELECT TOP (100) p.Id AS PartnerId, MAX(p.Name) AS PartnerName, COUNT(*) AS Lines, SUM(CASE WHEN s.IsOnTime = 1 AND s.IsComplete = 1 THEN 1 ELSE 0 END) AS Otif,
           SUM(s.ConfirmedQty) AS ConfirmedQty, SUM(CASE WHEN s.DeliveredQty > s.ConfirmedQty THEN s.ConfirmedQty ELSE s.DeliveredQty END) AS DeliveredQty
    FROM sales.OrderLineService AS s
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = s.PartnerId
    JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, s.PartnerId)
    WHERE s.CompanyId = @CompanyId AND s.PromisedDate BETWEEN @From AND @To AND (@AgentId IS NULL OR s.AgentId = @AgentId OR (@Team = 1 AND s.AgentId IN (SELECT ta.Id FROM sales.SalesAgent AS ta WHERE ta.ManagerAgentId = @AgentId)))
    GROUP BY p.Id
    ORDER BY COUNT(*) DESC, MAX(p.Name);
END;
GO
