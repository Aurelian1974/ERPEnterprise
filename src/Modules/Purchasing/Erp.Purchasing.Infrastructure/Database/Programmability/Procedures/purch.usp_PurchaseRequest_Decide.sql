CREATE OR ALTER PROCEDURE purch.usp_PurchaseRequest_Decide
    @CompanyId    int,
    @Id           bigint,
    @UserId       int,
    @Decision     tinyint,
    @Comment      nvarchar(1000) = NULL,
    @ChangedLines nvarchar(max) = NULL
AS
BEGIN
    -- Decizia aprobatorului pe nivelul curent al referatului (02.04 A2 3.2): aceleasi verificari ca la comenzi (53103, 53104) si, la aprobare, liniile micsorate
    -- (cel mult cantitatea solicitata, 53105) sau respinse, cu motiv, scrise in jurnal. Nivelul cerut nu scade (regula 4); returnarea readuce ciorna, iar aprobarile
    -- de dinainte nu mai conteaza la retrimitere (regula 5); respingerea e finala.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Level tinyint, @Required tinyint, @Author int, @Requester int, @Submitter int, @SubmittedAt datetime2(3), @CostCenter int;
    SELECT @Status = [Status], @Level = CurrentLevel, @Required = RequiredLevel, @Author = CreatedBy, @Requester = RequesterUserId, @Submitter = SubmittedBy,
           @SubmittedAt = SubmittedAt, @CostCenter = CostCenterId
    FROM purch.PurchaseRequest WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 53017, N'Referatul nu există.', 1;
    IF @Status <> 2
        THROW 53104, N'Referatul nu este în starea „De aprobat”.', 1;
    IF @UserId IN (@Author, @Requester, ISNULL(@Submitter, 0))
        THROW 53103, N'Solicitantul nu își aprobă referatul.', 1;
    DECLARE @RuleId int, @Kind tinyint, @RoleId int, @Min tinyint;
    SELECT @RuleId = RuleId, @Kind = ApproverKind, @RoleId = ApproverRoleId, @Min = MinApprovers
    FROM purch.fn_ApprovalSteps(@CompanyId, 'PurchaseRequest', @CostCenter) WHERE [Level] = @Level;

    -- Identitatea in care decide utilizatorul (A2, Nucleu 3.4): el insusi, daca e aprobator al nivelului, altfel un aprobator pe care il inlocuieste azi
    -- (core.fn_ActingUsers); autorul, solicitantul si cel care a trimis nu pot fi folositi ca identitate.
    DECLARE @Today date = CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'E. Europe Standard Time' AS date);
    DECLARE @Identity int = (
        SELECT TOP (1) x.UserId
        FROM core.fn_ActingUsers(@CompanyId, @UserId, @Today) AS x
        WHERE @RuleId IS NOT NULL AND x.UserId NOT IN (@Author, @Requester, ISNULL(@Submitter, 0)) AND (
               (@Kind = 1 AND EXISTS (SELECT 1 FROM core.UserRoleAssignment AS a JOIN core.[User] AS u ON u.Id = a.UserId
                                      WHERE a.UserId = x.UserId AND a.RoleId = @RoleId AND (a.CompanyId = @CompanyId OR a.CompanyId IS NULL) AND u.IsActive = 1))
            OR (@Kind = 2 AND EXISTS (SELECT 1 FROM purch.PurchaseApprovalRuleUser WHERE RuleId = @RuleId AND UserId = x.UserId))
            OR (@Kind = 3 AND EXISTS (SELECT 1 FROM core.DimensionValue WHERE Id = @CostCenter AND ResponsibleUserId = x.UserId)))
        ORDER BY x.IsSubstitute, x.UserId);

    IF EXISTS (SELECT 1 FROM purch.PurchaseApproval WHERE CompanyId = @CompanyId AND DocumentType = 'PurchaseRequest' AND DocumentId = @Id
                 AND COALESCE(OnBehalfOfUserId, UserId) = @Identity AND Decision = 1 AND DecidedAt >= @SubmittedAt AND [Level] <> @Level)
        THROW 53103, N'Același utilizator nu poate aproba două niveluri ale aceluiași referat.', 1;
    IF EXISTS (SELECT 1 FROM purch.PurchaseApproval WHERE CompanyId = @CompanyId AND DocumentType = 'PurchaseRequest' AND DocumentId = @Id
                 AND COALESCE(OnBehalfOfUserId, UserId) = @Identity AND [Level] = @Level AND DecidedAt >= @SubmittedAt)
        THROW 53104, N'Utilizatorul a decis deja acest nivel.', 1;
    IF @Identity IS NULL
    BEGIN
        -- Aprobatorul unui nivel urmator nu decide inaintea nivelului curent (A2-A2): 53104; altfel nu e aprobator: 53103.
        IF EXISTS (SELECT 1 FROM purch.fn_ApprovalSteps(@CompanyId, 'PurchaseRequest', @CostCenter) AS s
                   WHERE s.[Level] > @Level AND s.[Level] <= @Required AND (
                         (s.ApproverKind = 1 AND EXISTS (SELECT 1 FROM core.UserRoleAssignment AS a WHERE a.UserId = @UserId AND a.RoleId = s.ApproverRoleId
                                                         AND (a.CompanyId = @CompanyId OR a.CompanyId IS NULL)))
                      OR (s.ApproverKind = 2 AND EXISTS (SELECT 1 FROM purch.PurchaseApprovalRuleUser WHERE RuleId = s.RuleId AND UserId = @UserId))))
            THROW 53104, N'Nivelul dumneavoastră de aprobare urmează după nivelul curent.', 1;
        THROW 53103, N'Utilizatorul nu este aprobator al nivelului curent.', 1;
    END;

    DECLARE @Changes TABLE (LineId bigint PRIMARY KEY, ApprovedQty decimal(19,6) NULL, Reject bit NOT NULL, Reason nvarchar(300) NULL);
    IF @Decision = 1 AND @ChangedLines IS NOT NULL
        INSERT INTO @Changes SELECT LineId, ApprovedQty, ISNULL(Reject, 0), Reason
        FROM OPENJSON(@ChangedLines) WITH (LineId bigint, ApprovedQty decimal(19,6), Reject bit, Reason nvarchar(300));
    IF EXISTS (SELECT 1 FROM @Changes AS c LEFT JOIN purch.PurchaseRequestLine AS l ON l.Id = c.LineId AND l.RequestId = @Id
               WHERE l.Id IS NULL OR c.ApprovedQty < 0 OR c.ApprovedQty > l.Qty)
        THROW 53105, N'Cantitatea aprobată e între 0 și cantitatea solicitată, pe liniile referatului.', 1;

    INSERT INTO purch.PurchaseApproval (CompanyId, DocumentType, DocumentId, [Level], UserId, OnBehalfOfUserId, Decision, Comment, ChangedLinesJson)
    VALUES (@CompanyId, 'PurchaseRequest', @Id, @Level, @UserId, IIF(@Identity <> @UserId, @Identity, NULL), @Decision, NULLIF(LTRIM(RTRIM(@Comment)), N''),
        (SELECT c.LineId, l.ApprovedQty AS OldQty, c.ApprovedQty AS NewQty, c.Reject, c.Reason FROM @Changes AS c JOIN purch.PurchaseRequestLine AS l ON l.Id = c.LineId
         FOR JSON PATH));

    UPDATE l SET ApprovedQty = CASE WHEN c.Reject = 1 THEN 0 ELSE ISNULL(c.ApprovedQty, l.ApprovedQty) END,
                 LineStatus = CASE WHEN c.Reject = 1 THEN 2 ELSE l.LineStatus END, RejectReason = CASE WHEN c.Reject = 1 THEN c.Reason ELSE l.RejectReason END
    FROM purch.PurchaseRequestLine AS l JOIN @Changes AS c ON c.LineId = l.Id;

    DECLARE @NewStatus tinyint = @Status, @NewLevel tinyint = @Level;
    IF @Decision = 1
    BEGIN
        IF (SELECT COUNT(DISTINCT COALESCE(OnBehalfOfUserId, UserId)) FROM purch.PurchaseApproval WHERE CompanyId = @CompanyId AND DocumentType = 'PurchaseRequest' AND DocumentId = @Id
              AND [Level] = @Level AND Decision = 1 AND DecidedAt >= @SubmittedAt) >= @Min
        BEGIN
            IF @Level >= @Required SET @NewStatus = 3; ELSE SET @NewLevel = @Level + 1;
        END;
    END
    ELSE IF @Decision = 2
        SELECT @NewStatus = 1, @NewLevel = 0;
    ELSE
        SET @NewStatus = 7;

    UPDATE purch.PurchaseRequest
    SET [Status] = @NewStatus, CurrentLevel = @NewLevel, RequiredLevel = CASE WHEN @NewStatus = 1 THEN 0 ELSE RequiredLevel END,
        ApprovedAt = CASE WHEN @NewStatus = 3 THEN SYSUTCDATETIME() ELSE ApprovedAt END,
        EstimatedValueRon = ISNULL((SELECT SUM(ROUND(ISNULL(l.ApprovedQty, l.Qty) * l.EstimatedUnitPrice, 2)) FROM purch.PurchaseRequestLine AS l
                                    WHERE l.RequestId = @Id AND l.LineStatus = 1), 0),
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;
    IF @NewStatus = 1
        UPDATE purch.PurchaseRequestLine SET ApprovedQty = NULL, LineStatus = 1, RejectReason = NULL WHERE RequestId = @Id;

    IF @NewStatus <> @Status
        EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.PurchaseRequest', @DocumentId = @Id,
            @FromStatus = @Status, @ToStatus = @NewStatus, @Reason = @Comment, @UserId = @UserId;

    SELECT Id, Number, [Status], CurrentLevel, RequiredLevel, EstimatedValueRon, RowVersion FROM purch.PurchaseRequest WHERE Id = @Id;
END;
