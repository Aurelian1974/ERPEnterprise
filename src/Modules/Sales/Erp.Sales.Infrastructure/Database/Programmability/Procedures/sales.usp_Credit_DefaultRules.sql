CREATE OR ALTER PROCEDURE sales.usp_Credit_DefaultRules
    @CompanyId int,
    @UserId    int
AS
BEGIN
    -- Regulile implicite de aprobare a notelor de credit (02.03, V6 3.8), o singura data pe firma (CreditRulesSeeded): nivelul 0 operatorul de facturare
    -- pana la 1 000 lei, nivelul 1 seful vanzarilor pana la 25 000 lei, nivelul 2 directorul comercial fara limita. Firma le schimba din configurare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM sales.SalesSettings WHERE CompanyId = @CompanyId AND CreditRulesSeeded = 0)
        RETURN;

    INSERT INTO sales.SalesApprovalRule (CompanyId, Kind, AppliesTo, [Level], RoleId, MaxNetAmountRon, CreatedBy)
    SELECT @CompanyId, 3, 3, d.[Level], r.Id, d.MaxNet, @UserId
    FROM (VALUES (N'OPERATOR_FACTURARE', CAST(0 AS tinyint), CAST(1000 AS decimal(19,4))),
                 (N'SEF_VANZARI', 1, 25000),
                 (N'DIRECTOR_COMERCIAL', 2, NULL)) AS d (RoleCode, [Level], MaxNet)
    JOIN core.Role AS r ON r.Code = d.RoleCode
    WHERE NOT EXISTS (SELECT 1 FROM sales.SalesApprovalRule AS x WHERE x.CompanyId = @CompanyId AND x.Kind = 3 AND x.[Level] = d.[Level] AND x.RoleId = r.Id);

    UPDATE sales.SalesSettings SET CreditRulesSeeded = 1 WHERE CompanyId = @CompanyId;
END;
