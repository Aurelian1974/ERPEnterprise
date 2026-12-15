CREATE OR ALTER PROCEDURE sales.usp_CommissionScheme_List
    @CompanyId int
AS
BEGIN
    -- Schemele de comision ale firmei (02.03, V7 3.4), cu pragurile, grupele excluse si numarul agentilor care le folosesc.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT s.Id, s.Code, s.Name, s.Basis, s.RatePct, s.TargetBonusPct, s.TargetBonusBasis, s.LateCollectionDays, s.ValidFrom, s.ValidTo, s.IsActive, s.RowVersion,
           (SELECT COUNT(*) FROM sales.SalesAgent AS a WHERE a.CommissionSchemeId = s.Id) AS AgentCount,
           CAST(CASE WHEN EXISTS (SELECT 1 FROM sales.CommissionStatement AS st WHERE st.SchemeId = s.Id AND st.[Status] IN (2, 3)) THEN 1 ELSE 0 END AS bit) AS IsLocked
    FROM sales.CommissionScheme AS s WHERE s.CompanyId = @CompanyId ORDER BY s.CodeKey;

    SELECT t.SchemeId, t.FromAchievementPct, t.RatePct
    FROM sales.CommissionTier AS t JOIN sales.CommissionScheme AS s ON s.Id = t.SchemeId WHERE s.CompanyId = @CompanyId ORDER BY t.SchemeId, t.FromAchievementPct;

    SELECT e.SchemeId, e.ItemGroupId, g.Name AS ItemGroupName
    FROM sales.CommissionSchemeExcludedGroup AS e JOIN sales.CommissionScheme AS s ON s.Id = e.SchemeId JOIN core.ItemGroup AS g ON g.Id = e.ItemGroupId
    WHERE s.CompanyId = @CompanyId ORDER BY e.SchemeId, g.Name;
END;
GO
