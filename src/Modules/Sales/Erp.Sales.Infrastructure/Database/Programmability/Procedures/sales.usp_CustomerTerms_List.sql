CREATE OR ALTER PROCEDURE sales.usp_CustomerTerms_List
    @CompanyId   int,
    @OnlyBlocked bit = 0,
    @AgentId     int = NULL
AS
BEGIN
    -- Clientii cu conditii salvate in firma (02.03, V1 3.4), optional doar cei blocati sau doar ai unui agent; pentru listele ecranului v1-03.
    SET NOCOUNT ON;

    SELECT t.PartnerId, p.Code AS PartnerCode, p.Name AS PartnerName, p.FiscalCode, t.CustomerGroupId, g.Name AS CustomerGroupName, t.SalesChannelId,
           t.SalesAgentId, a.Name AS SalesAgentName, t.SalesZoneId, t.CurrencyCode, t.PaymentTermDays, t.CreditLimitAmount, t.CreditCheckMode,
           t.CashOnly, t.PayerPartnerId, t.IsBlocked, t.BlockReason, t.RowVersion
    FROM sales.CustomerTerms AS t
    JOIN core.Partner AS p ON p.Id = t.PartnerId
    JOIN sales.CustomerGroup AS g ON g.Id = t.CustomerGroupId
    LEFT JOIN sales.SalesAgent AS a ON a.Id = t.SalesAgentId
    WHERE t.CompanyId = @CompanyId AND (@OnlyBlocked = 0 OR t.IsBlocked = 1) AND (@AgentId IS NULL OR t.SalesAgentId = @AgentId)
    ORDER BY p.Name;
END;
