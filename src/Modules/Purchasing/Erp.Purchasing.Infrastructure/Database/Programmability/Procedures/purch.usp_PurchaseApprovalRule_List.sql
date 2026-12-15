CREATE OR ALTER PROCEDURE purch.usp_PurchaseApprovalRule_List
    @CompanyId    int,
    @DocumentType varchar(40)
AS
BEGIN
    -- Regulile active de aprobare ale unui tip de document, cu rolul si utilizatorii lor (02.04, A2 3.2). Seturile: 1 regulile, 2 utilizatorii pe regula.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id, r.[Level], r.ThresholdRon, r.Basis, r.CostCenterId, r.ApproverKind, r.ApproverRoleId, ro.Name AS ApproverRoleName, r.MinApprovers
    FROM purch.PurchaseApprovalRule AS r
    LEFT JOIN core.Role AS ro ON ro.Id = r.ApproverRoleId
    WHERE r.CompanyId = @CompanyId AND r.DocumentType = @DocumentType AND r.IsActive = 1
    ORDER BY r.[Level], r.CostCenterKey;

    SELECT u.RuleId, u.UserId, x.DisplayName AS UserName
    FROM purch.PurchaseApprovalRuleUser AS u
    JOIN purch.PurchaseApprovalRule AS r ON r.Id = u.RuleId
    JOIN core.[User] AS x ON x.Id = u.UserId
    WHERE r.CompanyId = @CompanyId AND r.DocumentType = @DocumentType AND r.IsActive = 1
    ORDER BY u.RuleId, x.DisplayName;
END;
