CREATE OR ALTER PROCEDURE sales.usp_SalesAgent_SetCommissionScheme
    @CompanyId int,
    @AgentId   int,
    @SchemeId  int = NULL,
    @UserId    int
AS
BEGIN
    -- Schema de comision a agentului (02.03, V7 3.4; V1 3.7). Agentul si schema sunt ale firmei (52020).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM sales.SalesAgent WHERE Id = @AgentId AND CompanyId = @CompanyId)
       OR (@SchemeId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.CommissionScheme WHERE Id = @SchemeId AND CompanyId = @CompanyId))
        THROW 52020, N'Agentul sau schema de comision nu există în firmă.', 1;

    UPDATE sales.SalesAgent SET CommissionSchemeId = @SchemeId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @AgentId;
END;
GO
