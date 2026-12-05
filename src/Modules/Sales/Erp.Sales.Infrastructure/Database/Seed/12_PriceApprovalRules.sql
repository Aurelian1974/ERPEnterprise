-- Regulile implicite de aprobare a exceptiilor de pret (02.03, V2 3.9) pentru firmele cu vanzari initializate inaintea V2.2, dupa rolurile Vanzarilor
-- (03_Roles.sql). O singura data pe firma (sales.usp_PriceApproval_DefaultRules verifica PriceRulesSeeded).
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @CompanyId int;
DECLARE companies CURSOR LOCAL FAST_FORWARD FOR SELECT CompanyId FROM sales.SalesSettings WHERE PriceRulesSeeded = 0;
OPEN companies;
FETCH NEXT FROM companies INTO @CompanyId;
WHILE @@FETCH_STATUS = 0
BEGIN
    EXEC sales.usp_PriceApproval_DefaultRules @CompanyId = @CompanyId, @UserId = 1;
    FETCH NEXT FROM companies INTO @CompanyId;
END;
CLOSE companies;
DEALLOCATE companies;
