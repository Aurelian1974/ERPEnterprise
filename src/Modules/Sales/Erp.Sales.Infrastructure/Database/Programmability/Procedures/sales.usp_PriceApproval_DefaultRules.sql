CREATE OR ALTER PROCEDURE sales.usp_PriceApproval_DefaultRules
    @CompanyId int,
    @UserId    int
AS
BEGIN
    -- Regulile implicite de aprobare a exceptiilor de pret (02.03, V2 3.9), o singura data pe firma (PriceRulesSeeded): nivelul 0 agentul de teren si
    -- telesales 5 %, key account 7 % discount manual; nivelul 1 seful vanzarilor: manual pana la 15 %, total pana la 35 %, marja pana la 3 %, sub cost cu
    -- motiv; nivelul 2 directorul comercial fara limite. Firma le schimba din configurare; nu se recreeaza.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM sales.SalesSettings WHERE CompanyId = @CompanyId AND PriceRulesSeeded = 0)
        RETURN;

    INSERT INTO sales.SalesApprovalRule (CompanyId, Kind, AppliesTo, [Level], RoleId, MaxManualDiscountPct, MaxTotalDiscountPct, MinMarginPct, AllowBelowCost, CreatedBy)
    SELECT @CompanyId, 1, 3, d.[Level], r.Id, d.MaxManual, d.MaxTotal, d.MinMargin, d.BelowCost, @UserId
    FROM (VALUES (N'AGENT_VANZARI', CAST(0 AS tinyint), CAST(5 AS decimal(9,4)), CAST(NULL AS decimal(9,4)), CAST(NULL AS decimal(9,4)), CAST(0 AS bit)),
                 (N'TELESALES', 0, 5, NULL, NULL, 0),
                 (N'KEY_ACCOUNT', 0, 7, NULL, NULL, 0),
                 (N'SEF_VANZARI', 1, 15, 35, 3, 1),
                 (N'DIRECTOR_COMERCIAL', 2, NULL, NULL, NULL, 1)) AS d (RoleCode, [Level], MaxManual, MaxTotal, MinMargin, BelowCost)
    JOIN core.Role AS r ON r.Code = d.RoleCode
    WHERE NOT EXISTS (SELECT 1 FROM sales.SalesApprovalRule AS x WHERE x.CompanyId = @CompanyId AND x.Kind = 1 AND x.[Level] = d.[Level] AND x.RoleId = r.Id);

    UPDATE sales.SalesSettings SET PriceRulesSeeded = 1 WHERE CompanyId = @CompanyId;
END;
