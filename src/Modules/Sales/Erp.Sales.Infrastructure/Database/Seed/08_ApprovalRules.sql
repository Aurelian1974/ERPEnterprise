-- Regulile implicite de aprobare pe valoare (02.03, V3 3.8) pentru firmele cu vanzari initializate inaintea V3.3, dupa rolurile Vanzarilor (03_Roles.sql).
-- O singura data pe firma (sales.usp_SalesApproval_DefaultRules verifica ApprovalRulesSeeded).
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @CompanyId int;
DECLARE companies CURSOR LOCAL FAST_FORWARD FOR SELECT CompanyId FROM sales.SalesSettings WHERE ApprovalRulesSeeded = 0;
OPEN companies;
FETCH NEXT FROM companies INTO @CompanyId;
WHILE @@FETCH_STATUS = 0
BEGIN
    EXEC sales.usp_SalesApproval_DefaultRules @CompanyId = @CompanyId, @UserId = 1;
    FETCH NEXT FROM companies INTO @CompanyId;
END;
CLOSE companies;
DEALLOCATE companies;