CREATE OR ALTER PROCEDURE purch.usp_PurchaseApproval_Pending
    @CompanyId int,
    @UserId    int
AS
BEGIN
    -- Documentele care asteapta decizia utilizatorului (02.04, A2 6, ListPendingForUserAsync; ecranul „De rezolvat”): comenzile „De aprobat” al caror nivel
    -- curent il poate decide utilizatorul si pe care nu le-a creat sau trimis el si nici n-a aprobat deja alt nivel al lor. Cele mai vechi primele.
    -- Inlocuitorii pe perioada (Nucleu) nu sunt inca tratati: IsSubstitute e mereu 0.
    SET NOCOUNT ON;

    SELECT 'PurchaseOrder' AS DocumentType, o.Id AS DocumentId, o.Number, o.CreatedBy AS AuthorUserId, o.NetAmountRon AS ValueRon, o.CurrentLevel AS [Level],
           o.SubmittedAt, CAST(0 AS bit) AS IsSubstitute
    FROM purch.PurchaseOrder AS o
    CROSS APPLY (SELECT CASE WHEN COUNT(DISTINCT ISNULL(CostCenterId, 0)) = 1 THEN MAX(CostCenterId) END AS CostCenterId
                 FROM purch.PurchaseOrderLine WHERE OrderId = o.Id) AS cc
    CROSS APPLY purch.fn_ApprovalSteps(@CompanyId, 'PurchaseOrder', cc.CostCenterId) AS s
    WHERE o.CompanyId = @CompanyId AND o.[Status] = 2 AND s.[Level] = o.CurrentLevel
      AND o.CreatedBy <> @UserId AND ISNULL(o.SubmittedBy, 0) <> @UserId
      AND ((s.ApproverKind = 1 AND EXISTS (SELECT 1 FROM core.UserRoleAssignment AS a JOIN core.[User] AS u ON u.Id = a.UserId
                                           WHERE a.UserId = @UserId AND a.RoleId = s.ApproverRoleId AND (a.CompanyId = @CompanyId OR a.CompanyId IS NULL) AND u.IsActive = 1))
        OR (s.ApproverKind = 2 AND EXISTS (SELECT 1 FROM purch.PurchaseApprovalRuleUser AS ru WHERE ru.RuleId = s.RuleId AND ru.UserId = @UserId))
        OR (s.ApproverKind = 3 AND EXISTS (SELECT 1 FROM core.DimensionValue AS d WHERE d.Id = cc.CostCenterId AND d.ResponsibleUserId = @UserId)))
      AND NOT EXISTS (SELECT 1 FROM purch.PurchaseApproval AS p WHERE p.CompanyId = @CompanyId AND p.DocumentType = 'PurchaseOrder' AND p.DocumentId = o.Id
                        AND p.UserId = @UserId AND p.DecidedAt >= o.SubmittedAt)
    ORDER BY o.SubmittedAt, o.Id;
END;
