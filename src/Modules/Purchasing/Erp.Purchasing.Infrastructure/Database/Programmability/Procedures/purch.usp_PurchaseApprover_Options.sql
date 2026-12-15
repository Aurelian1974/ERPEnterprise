CREATE OR ALTER PROCEDURE purch.usp_PurchaseApprover_Options
    @CompanyId int
AS
BEGIN
    -- Aprobatorii care se pot alege in regulile de aprobare (02.04, A2 3.2; macheta a2-06): rolurile si utilizatorii activi, nesistem, cu un rol in firma
    -- (sau la nivelul instalarii). Seturile: 1 rolurile, 2 utilizatorii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id, r.Name FROM core.Role AS r ORDER BY r.Name;

    SELECT u.Id AS UserId, u.DisplayName AS UserName
    FROM core.[User] AS u
    WHERE u.IsActive = 1 AND u.IsSystem = 0
      AND EXISTS (SELECT 1 FROM core.UserRoleAssignment AS a WHERE a.UserId = u.Id AND (a.CompanyId = @CompanyId OR a.CompanyId IS NULL))
    ORDER BY u.DisplayName;
END;
GO
