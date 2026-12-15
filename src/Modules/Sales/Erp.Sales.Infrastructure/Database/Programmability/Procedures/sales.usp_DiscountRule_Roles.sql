CREATE OR ALTER PROCEDURE sales.usp_DiscountRule_Roles
AS
BEGIN
    -- Rolurile carora li se poate da o regula de discount optionala (02.03, V2 3.6: DiscountRuleRole). Administratorul le poate adauga pe toate.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT r.Id, r.Code, r.Name FROM core.Role AS r WHERE r.Code <> N'ADMIN' ORDER BY r.Name;
END;
