CREATE OR ALTER PROCEDURE sales.usp_SalesAgent_List
    @CompanyId int
AS
BEGIN
    -- Agentii de vanzari ai firmei (02.03, V1 3.7), cu utilizatorul, seful de echipa si numarul de randuri deschise din portofoliu.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT a.Id, a.Code, a.Name, a.UserId, u.DisplayName AS UserName, a.EmployeeId, a.PartnerId, p.Name AS PartnerName, a.AgentKind, a.ManagerAgentId,
           m.Name AS ManagerName, a.DefaultWarehouseId, a.MaxDiscountPct, a.CommissionSchemeId, a.ValidFrom, a.ValidTo, a.IsActive,
           (SELECT COUNT(*) FROM sales.AgentPortfolio AS f WHERE f.AgentId = a.Id AND f.ValidTo IS NULL) AS OpenPortfolioRows,
           CAST(CASE WHEN EXISTS (SELECT 1 FROM sales.AgentPortfolio WHERE AgentId = a.Id OR SubstituteAgentId = a.Id)
                       OR EXISTS (SELECT 1 FROM sales.CustomerTerms WHERE SalesAgentId = a.Id) THEN 1 ELSE 0 END AS bit) AS IsUsed,
           a.RowVersion
    FROM sales.SalesAgent AS a
    LEFT JOIN core.[User] AS u ON u.Id = a.UserId
    LEFT JOIN core.Partner AS p ON p.Id = a.PartnerId
    LEFT JOIN sales.SalesAgent AS m ON m.Id = a.ManagerAgentId
    WHERE a.CompanyId = @CompanyId
    ORDER BY a.Code;
END;
