CREATE OR ALTER PROCEDURE purch.usp_PurchaseApproval_Decide
    @CompanyId    int,
    @DocumentType varchar(40),
    @DocumentId   bigint,
    @UserId       int,
    @Decision     tinyint,
    @Comment      nvarchar(1000) = NULL,
    @ChangedLines nvarchar(max) = NULL
AS
BEGIN
    -- Decizia unui aprobator pe nivelul curent al unui document (02.04, A2 3.2, A3 4.2); comuna referatelor si comenzilor, azi doar comenzile
    -- (DocumentType = 'PurchaseOrder'; referatul se adauga la A2). @Decision: 1 Aprobat, 2 Returnat (inapoi in ciorna), 3 Respins (comanda se anuleaza);
    -- returnarea si respingerea cer comentariu (53016). Aprobatorul nu modifica liniile comenzii (A3 4.2 punctul 3): @ChangedLines ramane gol.
    -- Documentul nu e „De aprobat”: 53104 (si cand utilizatorul a decis deja nivelul); autorul (creatorul sau cel care a trimis comanda), un utilizator
    -- care a aprobat deja alt nivel sau care nu e aprobator al nivelului curent (rol din firma, lista sau responsabilul centrului de cost): 53103;
    -- documentul lipseste: 53017. Inlocuitorii pe perioada (Nucleu 3.4, A2) decid in locul aprobatorului inlocuit; decizia poarta OnBehalfOfUserId. Cu MinApprovers > 1 nivelul se incheie cand l-au aprobat destui utilizatori distincti.
    -- Aprobarea comenzii sau a reviziei unui furnizor blocat in firma: 53010 (R154; blocarea de pe fisa partenerului o verifica handlerul); returnarea si respingerea trec.
    -- PurchaseOrder.Status: 1 ciorna, 2 de aprobat, 5 aprobata, 9 anulata. ApproverKind: 1 rolul, 2 lista de utilizatori, 3 responsabilul centrului de cost.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @DocumentType <> 'PurchaseOrder'
        THROW 53016, N'Tipul de document nu are aprobare în această versiune.', 1;
    IF @Decision NOT IN (1, 2, 3) OR (@Decision IN (2, 3) AND NULLIF(LTRIM(RTRIM(@Comment)), N'') IS NULL)
        THROW 53016, N'Decizia nu este validă; returnarea și respingerea cer un comentariu.', 1;

    DECLARE @Status tinyint, @Level tinyint, @Required tinyint, @Author int, @Submitter int, @NetRon decimal(19,4), @SubmittedAt datetime2(3), @Number nvarchar(30), @PendingRev tinyint, @PartnerId int;
    SELECT @Status = [Status], @Level = CurrentLevel, @Required = RequiredLevel, @Author = CreatedBy, @Submitter = SubmittedBy, @NetRon = NetAmountRon,
           @SubmittedAt = SubmittedAt, @Number = Number, @PendingRev = PendingRevisionStatus, @PartnerId = PartnerId
    FROM purch.PurchaseOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @DocumentId AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 53017, N'Comanda nu există.', 1;
    IF @Status <> 2
        THROW 53104, N'Comanda nu este în starea „De aprobat”.', 1;
    IF @UserId IN (@Author, ISNULL(@Submitter, 0))
        THROW 53103, N'Autorul comenzii nu o poate aproba.', 1;

    DECLARE @CostCenter int = (SELECT CASE WHEN COUNT(DISTINCT ISNULL(CostCenterId, 0)) = 1 THEN MAX(CostCenterId) END FROM purch.PurchaseOrderLine WHERE OrderId = @DocumentId);
    DECLARE @RuleId int, @Kind tinyint, @RoleId int, @Min tinyint;
    SELECT @RuleId = RuleId, @Kind = ApproverKind, @RoleId = ApproverRoleId, @Min = MinApprovers
    FROM purch.fn_ApprovalSteps(@CompanyId, @DocumentType, @CostCenter) WHERE [Level] = @Level;

    -- Identitatea in care decide utilizatorul (A2, Nucleu 3.4): el insusi, daca e aprobator al nivelului, altfel un aprobator pe care il inlocuieste azi
    -- (core.fn_ActingUsers); autorul comenzii nu poate fi folosit ca identitate.
    DECLARE @Today date = CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date);
    DECLARE @Identity int = (
        SELECT TOP (1) x.UserId
        FROM core.fn_ActingUsers(@CompanyId, @UserId, @Today) AS x
        WHERE @RuleId IS NOT NULL AND x.UserId NOT IN (@Author, ISNULL(@Submitter, 0)) AND (
               (@Kind = 1 AND EXISTS (SELECT 1 FROM core.UserRoleAssignment AS a JOIN core.[User] AS u ON u.Id = a.UserId
                                      WHERE a.UserId = x.UserId AND a.RoleId = @RoleId AND (a.CompanyId = @CompanyId OR a.CompanyId IS NULL) AND u.IsActive = 1))
            OR (@Kind = 2 AND EXISTS (SELECT 1 FROM purch.PurchaseApprovalRuleUser WHERE RuleId = @RuleId AND UserId = x.UserId))
            OR (@Kind = 3 AND EXISTS (SELECT 1 FROM core.DimensionValue WHERE Id = @CostCenter AND ResponsibleUserId = x.UserId)))
        ORDER BY x.IsSubstitute, x.UserId);

    IF EXISTS (SELECT 1 FROM purch.PurchaseApproval WHERE CompanyId = @CompanyId AND DocumentType = @DocumentType AND DocumentId = @DocumentId
                 AND COALESCE(OnBehalfOfUserId, UserId) = @Identity AND Decision = 1 AND DecidedAt >= @SubmittedAt AND [Level] <> @Level)
        THROW 53103, N'Același utilizator nu poate aproba două niveluri ale aceleiași comenzi.', 1;
    IF EXISTS (SELECT 1 FROM purch.PurchaseApproval WHERE CompanyId = @CompanyId AND DocumentType = @DocumentType AND DocumentId = @DocumentId
                 AND COALESCE(OnBehalfOfUserId, UserId) = @Identity AND [Level] = @Level AND DecidedAt >= @SubmittedAt)
        THROW 53104, N'Utilizatorul a decis deja acest nivel.', 1;
    IF @Identity IS NULL
        THROW 53103, N'Utilizatorul nu este aprobator al nivelului curent.', 1;
    IF @Decision = 1 AND EXISTS (SELECT 1 FROM purch.SupplierTerms WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND IsBlocked = 1)
        THROW 53010, N'Furnizorul este blocat în firmă; comanda nu se aprobă, ci se returnează sau se respinge.', 1;

    INSERT INTO purch.PurchaseApproval (CompanyId, DocumentType, DocumentId, [Level], UserId, OnBehalfOfUserId, Decision, Comment, ChangedLinesJson)
    VALUES (@CompanyId, @DocumentType, @DocumentId, @Level, @UserId, IIF(@Identity <> @UserId, @Identity, NULL), @Decision, NULLIF(LTRIM(RTRIM(@Comment)), N''), @ChangedLines);

    DECLARE @NewStatus tinyint = @Status, @NewLevel tinyint = @Level, @LevelDone bit = 0;
    IF @Decision = 1
    BEGIN
        DECLARE @Approved int = (SELECT COUNT(DISTINCT COALESCE(OnBehalfOfUserId, UserId)) FROM purch.PurchaseApproval
                                 WHERE CompanyId = @CompanyId AND DocumentType = @DocumentType AND DocumentId = @DocumentId AND [Level] = @Level AND Decision = 1
                                   AND DecidedAt >= @SubmittedAt);
        IF @Approved >= @Min
        BEGIN
            SET @LevelDone = 1;
            IF @Level >= @Required
                SET @NewStatus = ISNULL(@PendingRev, 5);   -- o revizie aprobata revine in starea de dinainte (Trimisa / Confirmata)
            ELSE
                SET @NewLevel = @Level + 1;
        END;
    END
    ELSE IF @PendingRev IS NOT NULL
    BEGIN
        -- Revizia returnata sau respinsa: comanda revine la versiunea anterioara, in starea ei; furnizorul a lucrat tot timpul pe ea (A3 4.6).
        EXEC purch.usp_PurchaseOrder_RestoreRevision @CompanyId = @CompanyId, @Id = @DocumentId, @ActorId = @UserId;
        SELECT @NewStatus = @PendingRev, @NewLevel = 0;
    END
    ELSE IF @Decision = 2
        SELECT @NewStatus = 1, @NewLevel = 0;
    ELSE
        SELECT @NewStatus = 9, @NewLevel = @Level;

    DECLARE @RevisionApproved bit = CASE WHEN @PendingRev IS NOT NULL AND @Decision = 1 AND @NewStatus = @PendingRev THEN 1 ELSE 0 END;

    UPDATE purch.PurchaseOrder
    SET [Status] = @NewStatus, CurrentLevel = @NewLevel,
        RequiredLevel = CASE WHEN @NewStatus = 1 THEN 0 ELSE RequiredLevel END,
        ApprovedNetAmountRon = CASE WHEN @NewStatus = 5 OR @RevisionApproved = 1 THEN NetAmountRon ELSE ApprovedNetAmountRon END,
        PendingRevisionStatus = CASE WHEN @PendingRev IS NOT NULL AND (@Decision <> 1 OR @LevelDone = 1 AND @NewStatus = @PendingRev) THEN NULL ELSE PendingRevisionStatus END,
        CancelledAt = CASE WHEN @NewStatus = 9 THEN SYSUTCDATETIME() END, CancelReason = CASE WHEN @NewStatus = 9 THEN LEFT(@Comment, 500) END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @DocumentId;

    IF @NewStatus <> @Status
        EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.PurchaseOrder', @DocumentId = @DocumentId,
            @FromStatus = @Status, @ToStatus = @NewStatus, @Reason = @Comment, @UserId = @UserId;

    SELECT Id, Number, [Status], CurrentLevel, RequiredLevel, @LevelDone AS LevelDone, PartnerId, @RevisionApproved AS RevisionApproved, Revision, RowVersion
    FROM purch.PurchaseOrder WHERE Id = @DocumentId;
END;
