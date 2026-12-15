CREATE OR ALTER PROCEDURE sales.usp_AgentPortfolio_SyncTerms
    @CompanyId int,
    @PartnerId int,
    @Today     date,
    @ActorId   int
AS
BEGIN
    -- CustomerTerms.SalesAgentId e scurtatura pentru agentul principal al clientului (V1 3.4): il aliniaza la randul principal valabil azi
    -- (@Today, ziua Romaniei data de aplicatie). Chemata de procedurile portofoliului, in tranzactia lor.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @AgentId int = (
        SELECT TOP (1) AgentId FROM sales.AgentPortfolio
        WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND IsPrimary = 1 AND ValidFrom <= @Today AND (ValidTo IS NULL OR ValidTo >= @Today)
        ORDER BY ValidFrom DESC);

    UPDATE sales.CustomerTerms
    SET SalesAgentId = @AgentId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND (SalesAgentId <> @AgentId OR (SalesAgentId IS NULL AND @AgentId IS NOT NULL)
                                                                 OR (SalesAgentId IS NOT NULL AND @AgentId IS NULL));
END;
