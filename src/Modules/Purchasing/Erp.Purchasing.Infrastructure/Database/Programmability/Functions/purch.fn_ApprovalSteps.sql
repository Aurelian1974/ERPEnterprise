CREATE OR ALTER FUNCTION purch.fn_ApprovalSteps (@CompanyId int, @DocumentType varchar(40), @CostCenterId int)
RETURNS TABLE
AS
RETURN
    -- Regulile active ale unui tip de document, cate una pe nivel (02.04, A2 3.2): regula centrului de cost al documentului are prioritate fata de
    -- regula generala a nivelului. Folosita la calculul nivelului cerut, la plan si la verificarea aprobatorului.
    SELECT r.Id AS RuleId, r.[Level], r.ThresholdRon, r.Basis, r.ApproverKind, r.ApproverRoleId, r.MinApprovers, r.CostCenterId
    FROM (
        SELECT x.Id, x.[Level], x.ThresholdRon, x.Basis, x.ApproverKind, x.ApproverRoleId, x.MinApprovers, x.CostCenterId,
               ROW_NUMBER() OVER (PARTITION BY x.[Level] ORDER BY CASE WHEN x.CostCenterId IS NULL THEN 1 ELSE 0 END) AS Rn
        FROM purch.PurchaseApprovalRule AS x
        WHERE x.CompanyId = @CompanyId AND x.DocumentType = @DocumentType AND x.IsActive = 1 AND (x.CostCenterId IS NULL OR x.CostCenterId = @CostCenterId)
    ) AS r
    WHERE r.Rn = 1;
