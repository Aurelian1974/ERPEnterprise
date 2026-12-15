CREATE OR ALTER PROCEDURE purch.usp_PurchaseApproval_Pending
    @CompanyId int,
    @UserId    int
AS
BEGIN
    -- Documentele care asteapta decizia utilizatorului (02.04, A2 6, ListPendingForUserAsync; ecranul „De rezolvat”): comenzile „De aprobat” al caror nivel
    -- curent il poate decide utilizatorul si pe care nu le-a creat sau trimis el si nici n-a aprobat deja alt nivel al lor. Cele mai vechi primele.
    -- Inlocuitorii pe perioada (Nucleu 3.4, A2): utilizatorul decide si in locul aprobatorilor pe care ii inlocuieste azi (core.fn_ActingUsers); IsSubstitute = 1
    -- cand documentul e al lui doar prin inlocuire. Autorul nu decide nici prin inlocuire.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Today date = CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'E. Europe Standard Time' AS date);

    SELECT d.DocumentType, d.DocumentId, d.Number, d.AuthorUserId, d.ValueRon, d.[Level], d.SubmittedAt, CAST(MIN(CAST(d.IsSub AS int)) AS bit) AS IsSubstitute
    FROM (
        SELECT 'PurchaseOrder' AS DocumentType, o.Id AS DocumentId, o.Number, o.CreatedBy AS AuthorUserId, o.NetAmountRon AS ValueRon, o.CurrentLevel AS [Level],
               o.SubmittedAt, CAST(x.IsSubstitute AS int) AS IsSub
        FROM purch.PurchaseOrder AS o
        CROSS APPLY (SELECT CASE WHEN COUNT(DISTINCT ISNULL(CostCenterId, 0)) = 1 THEN MAX(CostCenterId) END AS CostCenterId
                     FROM purch.PurchaseOrderLine WHERE OrderId = o.Id) AS cc
        CROSS APPLY purch.fn_ApprovalSteps(@CompanyId, 'PurchaseOrder', cc.CostCenterId) AS s
        CROSS APPLY core.fn_ActingUsers(@CompanyId, @UserId, @Today) AS x
        WHERE o.CompanyId = @CompanyId AND o.[Status] = 2 AND s.[Level] = o.CurrentLevel
          AND o.CreatedBy <> @UserId AND ISNULL(o.SubmittedBy, 0) <> @UserId
          AND o.CreatedBy <> x.UserId AND ISNULL(o.SubmittedBy, 0) <> x.UserId
          AND ((s.ApproverKind = 1 AND EXISTS (SELECT 1 FROM core.UserRoleAssignment AS a JOIN core.[User] AS u ON u.Id = a.UserId
                                               WHERE a.UserId = x.UserId AND a.RoleId = s.ApproverRoleId AND (a.CompanyId = @CompanyId OR a.CompanyId IS NULL) AND u.IsActive = 1))
            OR (s.ApproverKind = 2 AND EXISTS (SELECT 1 FROM purch.PurchaseApprovalRuleUser AS ru WHERE ru.RuleId = s.RuleId AND ru.UserId = x.UserId))
            OR (s.ApproverKind = 3 AND EXISTS (SELECT 1 FROM core.DimensionValue AS dv WHERE dv.Id = cc.CostCenterId AND dv.ResponsibleUserId = x.UserId)))
          AND NOT EXISTS (SELECT 1 FROM purch.PurchaseApproval AS p WHERE p.CompanyId = @CompanyId AND p.DocumentType = 'PurchaseOrder' AND p.DocumentId = o.Id
                            AND COALESCE(p.OnBehalfOfUserId, p.UserId) = x.UserId AND p.DecidedAt >= o.SubmittedAt)
    ) AS d
    GROUP BY d.DocumentType, d.DocumentId, d.Number, d.AuthorUserId, d.ValueRon, d.[Level], d.SubmittedAt
    ORDER BY d.SubmittedAt, d.DocumentId;
END;
