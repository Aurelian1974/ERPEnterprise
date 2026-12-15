CREATE OR ALTER PROCEDURE sales.usp_SalesApproval_DefaultRules
    @CompanyId int,
    @UserId    int
AS
BEGIN
    -- Regulile implicite de aprobare pe valoare (02.03, V3 3.8), o singura data pe firma (ApprovalRulesSeeded): nivelul 0 agentul si telesales pana la
    -- 30 000 lei, key account pana la 150 000 lei, fara zile de plata peste conditiile clientului; nivelul 1 seful vanzarilor pana la 500 000 lei si 30 de
    -- zile; nivelul 2 directorul comercial fara limite. Firma le schimba sau le sterge din configurare; nu se recreeaza.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM sales.SalesSettings WHERE CompanyId = @CompanyId AND ApprovalRulesSeeded = 0)
        RETURN;

    INSERT INTO sales.SalesApprovalRule (CompanyId, Kind, AppliesTo, [Level], RoleId, MaxNetAmountRon, MaxExtraPaymentDays, CreatedBy)
    SELECT @CompanyId, 2, 3, d.[Level], r.Id, d.MaxNet, d.MaxDays, @UserId
    FROM (VALUES (N'AGENT_VANZARI', CAST(0 AS tinyint), CAST(30000 AS decimal(19,4)), CAST(0 AS smallint)),
                 (N'TELESALES', 0, 30000, 0),
                 (N'KEY_ACCOUNT', 0, 150000, 0),
                 (N'SEF_VANZARI', 1, 500000, 30),
                 (N'DIRECTOR_COMERCIAL', 2, NULL, NULL)) AS d (RoleCode, [Level], MaxNet, MaxDays)
    JOIN core.Role AS r ON r.Code = d.RoleCode
    WHERE NOT EXISTS (SELECT 1 FROM sales.SalesApprovalRule AS x WHERE x.CompanyId = @CompanyId AND x.Kind = 2 AND x.[Level] = d.[Level] AND x.RoleId = r.Id);

    UPDATE sales.SalesSettings SET ApprovalRulesSeeded = 1 WHERE CompanyId = @CompanyId;
END;