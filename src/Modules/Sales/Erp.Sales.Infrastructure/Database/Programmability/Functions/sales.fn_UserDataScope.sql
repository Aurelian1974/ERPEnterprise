CREATE OR ALTER FUNCTION sales.fn_UserDataScope (@CompanyId int, @UserId int)
RETURNS TABLE
AS
RETURN
    -- Vizibilitatea utilizatorului in vanzari (02.03, V1 3.7): cel mai larg scop dintre rolurile lui din firma care au scop (atribuirile desfacute pe firme de core.fn_AssignmentScope; 1 toti clientii · 2 echipa ·
    -- 3 portofoliul); fara niciun rol cu scop, 1. Agentul cu scop 3 care conduce o echipa (are agenti activi in subordine) vede echipa (2).
    WITH Agent AS (
        SELECT a.Id FROM sales.SalesAgent AS a WHERE a.CompanyId = @CompanyId AND a.UserId = @UserId AND a.IsActive = 1
    ),
    RoleScope AS (
        SELECT MIN(s.Scope) AS Scope
        FROM core.fn_AssignmentScope(@UserId) AS ura
        JOIN sales.RoleDataScope AS s ON s.RoleId = ura.RoleId
        WHERE ura.CompanyId = @CompanyId
    )
    SELECT CAST(CASE WHEN r.Scope IS NULL THEN 1
                     WHEN r.Scope = 3 AND EXISTS (SELECT 1 FROM sales.SalesAgent AS s JOIN Agent AS a ON s.ManagerAgentId = a.Id WHERE s.IsActive = 1) THEN 2
                     ELSE r.Scope END AS tinyint) AS Scope,
           (SELECT Id FROM Agent) AS AgentId
    FROM RoleScope AS r;
