CREATE OR ALTER PROCEDURE sales.usp_CustomerTerms_WithoutLimit
    @CompanyId  int,
    @PartnerIds core.IdList READONLY,
    @UserId     int,
    @OnDate     date
AS
BEGIN
    -- Din clientii dati, cei fara limita de credit in conditiile firmei (sau fara conditii salvate), pentru lista limitelor vechi ramase pe fisa
    -- partenerului (R98). Vizibilitatea pe portofoliu (V1 3.7): la scop 2 sau 3 doar clientii echipei sau ai agentului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Scope tinyint = (SELECT Scope FROM sales.fn_UserDataScope(@CompanyId, @UserId));

    SELECT x.Id
    FROM @PartnerIds AS x
    WHERE NOT EXISTS (SELECT 1 FROM sales.CustomerTerms AS t WHERE t.CompanyId = @CompanyId AND t.PartnerId = x.Id AND t.CreditLimitAmount IS NOT NULL)
      AND (@Scope = 1 OR x.Id IN (SELECT PartnerId FROM sales.fn_VisibleCustomers(@CompanyId, @UserId, @OnDate)));
END;
