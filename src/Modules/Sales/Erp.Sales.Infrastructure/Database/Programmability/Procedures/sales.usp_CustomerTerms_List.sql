CREATE OR ALTER PROCEDURE sales.usp_CustomerTerms_List
    @CompanyId   int,
    @OnlyBlocked bit = 0,
    @AgentId     int = NULL,
    @UserId      int,
    @OnDate      date
AS
BEGIN
    -- Clientii cu conditii salvate in firma (02.03, V1 3.4), optional doar cei blocati sau doar ai unui agent; pentru listele ecranului v1-03.
    -- Vizibilitatea pe portofoliu (V1 3.7): la scop 2 sau 3 doar clientii echipei sau ai agentului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Scope tinyint = (SELECT Scope FROM sales.fn_UserDataScope(@CompanyId, @UserId));

    SELECT t.PartnerId, p.Code AS PartnerCode, p.Name AS PartnerName, p.FiscalCode, t.CustomerGroupId, g.Name AS CustomerGroupName, t.SalesChannelId,
           t.SalesAgentId, a.Name AS SalesAgentName, t.SalesZoneId, t.CurrencyCode, t.PaymentTermDays, t.CreditLimitAmount, t.CreditCheckMode,
           t.CashOnly, t.PayerPartnerId, t.IsBlocked, t.BlockReason, t.RowVersion
    FROM sales.CustomerTerms AS t
    JOIN core.Partner AS p ON p.Id = t.PartnerId
    JOIN sales.CustomerGroup AS g ON g.Id = t.CustomerGroupId
    LEFT JOIN sales.SalesAgent AS a ON a.Id = t.SalesAgentId
    WHERE t.CompanyId = @CompanyId AND (@OnlyBlocked = 0 OR t.IsBlocked = 1) AND (@AgentId IS NULL OR t.SalesAgentId = @AgentId)
      AND (@Scope = 1 OR t.PartnerId IN (SELECT PartnerId FROM sales.fn_VisibleCustomers(@CompanyId, @UserId, @OnDate)))
    ORDER BY p.Name;
END;
