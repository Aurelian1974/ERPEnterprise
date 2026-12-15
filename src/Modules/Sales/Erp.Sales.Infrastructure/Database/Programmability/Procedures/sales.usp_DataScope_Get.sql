CREATE OR ALTER PROCEDURE sales.usp_DataScope_Get
    @CompanyId int,
    @UserId    int,
    @OnDate    date,
    @PartnerId int = NULL
AS
BEGIN
    -- Vizibilitatea utilizatorului in firma (02.03, V1 3.7): scopul, agentul lui si, daca s-a dat un client, daca il vede (la scop 1 mereu).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT s.Scope, s.AgentId,
           CAST(CASE WHEN s.Scope = 1 OR @PartnerId IS NULL
                       OR EXISTS (SELECT 1 FROM sales.fn_VisibleCustomers(@CompanyId, @UserId, @OnDate) AS v WHERE v.PartnerId = @PartnerId)
                     THEN 1 ELSE 0 END AS bit) AS SeesPartner
    FROM sales.fn_UserDataScope(@CompanyId, @UserId) AS s;
END;
