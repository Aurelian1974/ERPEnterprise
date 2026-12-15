CREATE OR ALTER PROCEDURE sales.usp_SalesZone_List
    @CompanyId int
AS
BEGIN
    -- Zonele comerciale ale firmei (02.03, V1 3.7), cu nivelul in arbore (1 regiune, 2 judet, 3 sector sau traseu). IsUsed: zona apare pe un client,
    -- un punct de livrare sau un portofoliu (codul nu se mai schimba, 52014).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    WITH Tree AS (
        SELECT Id, CAST(1 AS tinyint) AS Level FROM sales.SalesZone WHERE CompanyId = @CompanyId AND ParentZoneId IS NULL
        UNION ALL
        SELECT z.Id, CAST(t.Level + 1 AS tinyint) FROM sales.SalesZone AS z JOIN Tree AS t ON z.ParentZoneId = t.Id
    )
    SELECT z.Id, z.Code, z.Name, z.ParentZoneId, z.CountyCode, z.IsActive, t.Level,
           CAST(CASE WHEN EXISTS (SELECT 1 FROM sales.CustomerTerms WHERE SalesZoneId = z.Id)
                       OR EXISTS (SELECT 1 FROM sales.CustomerDeliveryPoint WHERE SalesZoneId = z.Id)
                       OR EXISTS (SELECT 1 FROM sales.AgentPortfolio WHERE SalesZoneId = z.Id) THEN 1 ELSE 0 END AS bit) AS IsUsed,
           z.RowVersion
    FROM sales.SalesZone AS z
    JOIN Tree AS t ON t.Id = z.Id
    WHERE z.CompanyId = @CompanyId
    ORDER BY z.Code;
END;
