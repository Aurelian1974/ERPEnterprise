-- Regulile de aprobare livrate pentru comenzile la furnizor (02.04, A3 4.2) ale firmelor care au deja setarile Achizitiilor (cele noi le primesc la activarea
-- modulului, purch.usp_PurchaseSettings_Ensure). Idempotent (MIG-06): o firma cu reguli pentru comenzi nu se atinge, deci ce a schimbat clientul ramane.
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @CompanyId int;
DECLARE company_cursor CURSOR LOCAL FAST_FORWARD FOR SELECT CompanyId FROM purch.PurchaseSettings;
OPEN company_cursor;
FETCH NEXT FROM company_cursor INTO @CompanyId;
WHILE @@FETCH_STATUS = 0
BEGIN
    EXEC purch.usp_PurchaseApprovalRule_EnsureDefaults @CompanyId = @CompanyId, @UserId = 1;
    FETCH NEXT FROM company_cursor INTO @CompanyId;
END;
CLOSE company_cursor;
DEALLOCATE company_cursor;
