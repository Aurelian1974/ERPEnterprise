CREATE OR ALTER PROCEDURE sales.usp_AgentPortfolio_List
    @CompanyId int,
    @AgentId   int = NULL,
    @PartnerId int = NULL
AS
BEGIN
    -- Randurile de portofoliu ale firmei (02.03, V1 3.7), optional ale unui agent (ca titular sau inlocuitor) sau ale unui client.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT f.Id, f.AgentId, a.Code AS AgentCode, a.Name AS AgentName, f.PartnerId, p.Name AS PartnerName, f.SalesZoneId, z.Name AS SalesZoneName,
           f.CustomerGroupId, g.Name AS CustomerGroupName, f.IsPrimary, f.SubstituteAgentId, s.Name AS SubstituteAgentName, f.SubstituteFrom,
           f.SubstituteTo, f.ValidFrom, f.ValidTo, f.RowVersion
    FROM sales.AgentPortfolio AS f
    JOIN sales.SalesAgent AS a ON a.Id = f.AgentId
    LEFT JOIN sales.SalesAgent AS s ON s.Id = f.SubstituteAgentId
    LEFT JOIN core.Partner AS p ON p.Id = f.PartnerId
    LEFT JOIN sales.SalesZone AS z ON z.Id = f.SalesZoneId
    LEFT JOIN sales.CustomerGroup AS g ON g.Id = f.CustomerGroupId
    WHERE f.CompanyId = @CompanyId
      AND (@AgentId IS NULL OR f.AgentId = @AgentId OR f.SubstituteAgentId = @AgentId)
      AND (@PartnerId IS NULL OR f.PartnerId = @PartnerId)
    ORDER BY f.ValidTo, a.Code, p.Name, z.Name, g.Name;
END;
