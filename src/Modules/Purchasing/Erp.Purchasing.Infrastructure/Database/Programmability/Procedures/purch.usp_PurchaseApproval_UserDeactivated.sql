CREATE OR ALTER PROCEDURE purch.usp_PurchaseApproval_UserDeactivated
    @UserId int
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem sau operatie a instalarii: prelucreaza randurile tuturor firmelor.
    -- Documentele „De aprobat” (referate si comenzi) care il aveau pe utilizatorul dezactivat ca aprobator desemnat pe nivelul curent: aprobator anume (regula cu
    -- utilizatori) sau responsabil al centrului de cost (02.04, A2 5.2, UtilizatorDezactivat). Pentru fiecare, cati aprobatori activi mai are nivelul si
    -- inlocuitorii activi ai utilizatorului de azi (core.ApproverSubstitute), ca aplicatia sa-i anunte pe ei sau, la nevoie, Seful achizitiilor. Al doilea set:
    -- regulile cu utilizatori anume ramase cu mai putini aprobatori activi decat MinApprovers.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Today date = CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'E. Europe Standard Time' AS date);

    SELECT d.CompanyId, d.DocumentType, d.DocumentId, d.Number, d.[Level],
           (SELECT COUNT(*) FROM purch.PurchaseApprovalRuleUser AS ru JOIN core.[User] AS u ON u.Id = ru.UserId AND u.IsActive = 1
            WHERE ru.RuleId = d.RuleId AND ru.UserId <> @UserId) AS ActiveApprovers,
           d.ApproverKind,
           (SELECT STRING_AGG(CAST(s.SubstituteUserId AS nvarchar(20)), N',') FROM core.ApproverSubstitute AS s JOIN core.[User] AS su ON su.Id = s.SubstituteUserId AND su.IsActive = 1
            WHERE s.CompanyId = d.CompanyId AND s.UserId = @UserId AND @Today BETWEEN s.ValidFrom AND s.ValidTo) AS SubstituteIds
    FROM (
        SELECT o.CompanyId, 'PurchaseOrder' AS DocumentType, o.Id AS DocumentId, o.Number, o.CurrentLevel AS [Level], s.RuleId, s.ApproverKind
        FROM purch.PurchaseOrder AS o
        CROSS APPLY (SELECT CASE WHEN COUNT(DISTINCT ISNULL(CostCenterId, 0)) = 1 THEN MAX(CostCenterId) END AS CostCenterId FROM purch.PurchaseOrderLine WHERE OrderId = o.Id) AS cc
        CROSS APPLY purch.fn_ApprovalSteps(o.CompanyId, 'PurchaseOrder', cc.CostCenterId) AS s
        WHERE o.[Status] = 2 AND s.[Level] = o.CurrentLevel
          AND ((s.ApproverKind = 2 AND EXISTS (SELECT 1 FROM purch.PurchaseApprovalRuleUser AS ru WHERE ru.RuleId = s.RuleId AND ru.UserId = @UserId))
            OR (s.ApproverKind = 3 AND EXISTS (SELECT 1 FROM core.DimensionValue AS dv WHERE dv.Id = cc.CostCenterId AND dv.ResponsibleUserId = @UserId)))
        UNION ALL
        SELECT r.CompanyId, 'PurchaseRequest', r.Id, r.Number, r.CurrentLevel, s.RuleId, s.ApproverKind
        FROM purch.PurchaseRequest AS r
        CROSS APPLY purch.fn_ApprovalSteps(r.CompanyId, 'PurchaseRequest', r.CostCenterId) AS s
        WHERE r.[Status] = 2 AND s.[Level] = r.CurrentLevel
          AND ((s.ApproverKind = 2 AND EXISTS (SELECT 1 FROM purch.PurchaseApprovalRuleUser AS ru WHERE ru.RuleId = s.RuleId AND ru.UserId = @UserId))
            OR (s.ApproverKind = 3 AND EXISTS (SELECT 1 FROM core.DimensionValue AS dv WHERE dv.Id = r.CostCenterId AND dv.ResponsibleUserId = @UserId)))
    ) AS d;

    SELECT r.CompanyId, r.DocumentType, r.[Level], r.MinApprovers,
           (SELECT COUNT(*) FROM purch.PurchaseApprovalRuleUser AS ru JOIN core.[User] AS u ON u.Id = ru.UserId AND u.IsActive = 1 WHERE ru.RuleId = r.Id) AS ActiveApprovers
    FROM purch.PurchaseApprovalRule AS r
    WHERE r.IsActive = 1 AND r.ApproverKind = 2 AND EXISTS (SELECT 1 FROM purch.PurchaseApprovalRuleUser AS ru WHERE ru.RuleId = r.Id AND ru.UserId = @UserId)
      AND (SELECT COUNT(*) FROM purch.PurchaseApprovalRuleUser AS ru JOIN core.[User] AS u ON u.Id = ru.UserId AND u.IsActive = 1 WHERE ru.RuleId = r.Id) < r.MinApprovers;
END;
