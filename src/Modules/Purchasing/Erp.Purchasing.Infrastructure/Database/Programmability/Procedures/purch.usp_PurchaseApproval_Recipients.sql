CREATE OR ALTER PROCEDURE purch.usp_PurchaseApproval_Recipients
    @CompanyId    int,
    @DocumentType varchar(40),
    @DocumentId   bigint
AS
BEGIN
    -- Cine trebuie anuntat ca un document asteapta decizia nivelului lui curent (02.04, A2 6; Nucleu 3.4): aprobatorii nivelului (rol, utilizatori anume sau
    -- responsabilul centrului de cost) si inlocuitorii lor de azi (core.ApproverSubstitute), fara autor, solicitant, cel care a trimis si cei care au decis deja
    -- nivelul de la ultima trimitere. IsSubstitute = 1 cand destinatarul primeste documentul doar ca inlocuitor. Fara randuri daca documentul nu e „De aprobat”.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Today date = CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'E. Europe Standard Time' AS date);
    DECLARE @Number nvarchar(50), @Level tinyint, @CostCenter int, @SubmittedAt datetime2(3), @Author int, @Requester int, @Submitter int, @Status tinyint;

    IF @DocumentType = 'PurchaseOrder'
        SELECT @Number = o.Number, @Level = o.CurrentLevel, @SubmittedAt = o.SubmittedAt, @Author = o.CreatedBy, @Requester = NULL, @Submitter = o.SubmittedBy, @Status = o.[Status],
               @CostCenter = (SELECT CASE WHEN COUNT(DISTINCT ISNULL(CostCenterId, 0)) = 1 THEN MAX(CostCenterId) END FROM purch.PurchaseOrderLine WHERE OrderId = o.Id)
        FROM purch.PurchaseOrder AS o WHERE o.Id = @DocumentId AND o.CompanyId = @CompanyId;
    ELSE IF @DocumentType = 'PurchaseRequest'
        SELECT @Number = r.Number, @Level = r.CurrentLevel, @SubmittedAt = r.SubmittedAt, @Author = r.CreatedBy, @Requester = r.RequesterUserId, @Submitter = r.SubmittedBy,
               @Status = r.[Status], @CostCenter = r.CostCenterId
        FROM purch.PurchaseRequest AS r WHERE r.Id = @DocumentId AND r.CompanyId = @CompanyId;

    IF @Status IS NULL OR @Status <> 2
        RETURN;

    DECLARE @Principals TABLE (UserId int NOT NULL PRIMARY KEY);
    INSERT INTO @Principals (UserId)
    SELECT DISTINCT p.UserId
    FROM purch.fn_ApprovalSteps(@CompanyId, @DocumentType, @CostCenter) AS s
    CROSS APPLY (
        SELECT a.UserId FROM core.UserRoleAssignment AS a WHERE s.ApproverKind = 1 AND a.RoleId = s.ApproverRoleId AND (a.CompanyId = @CompanyId OR a.CompanyId IS NULL)
        UNION
        SELECT ru.UserId FROM purch.PurchaseApprovalRuleUser AS ru WHERE s.ApproverKind = 2 AND ru.RuleId = s.RuleId
        UNION
        SELECT dv.ResponsibleUserId FROM core.DimensionValue AS dv WHERE s.ApproverKind = 3 AND dv.Id = @CostCenter AND dv.ResponsibleUserId IS NOT NULL
    ) AS p
    JOIN core.[User] AS u ON u.Id = p.UserId AND u.IsActive = 1
    WHERE s.[Level] = @Level;

    SELECT @Number AS Number, @Level AS [Level], @SubmittedAt AS SubmittedAt, c.UserId, CAST(MIN(c.IsSub) AS bit) AS IsSubstitute
    FROM (
        SELECT p.UserId, 0 AS IsSub, p.UserId AS Principal FROM @Principals AS p
        UNION ALL
        SELECT s.SubstituteUserId, 1, s.UserId
        FROM core.ApproverSubstitute AS s
        JOIN @Principals AS p ON p.UserId = s.UserId
        JOIN core.[User] AS su ON su.Id = s.SubstituteUserId AND su.IsActive = 1
        WHERE s.CompanyId = @CompanyId AND @Today BETWEEN s.ValidFrom AND s.ValidTo
    ) AS c
    WHERE c.UserId NOT IN (ISNULL(@Author, 0), ISNULL(@Requester, 0), ISNULL(@Submitter, 0))
      AND c.Principal NOT IN (ISNULL(@Author, 0), ISNULL(@Requester, 0), ISNULL(@Submitter, 0))
      AND NOT EXISTS (SELECT 1 FROM purch.PurchaseApproval AS d
                      WHERE d.CompanyId = @CompanyId AND d.DocumentType = @DocumentType AND d.DocumentId = @DocumentId AND d.[Level] = @Level
                        AND d.DecidedAt >= @SubmittedAt AND COALESCE(d.OnBehalfOfUserId, d.UserId) = c.Principal)
    GROUP BY c.UserId;
END;
