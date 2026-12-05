CREATE OR ALTER PROCEDURE sales.usp_Credit_Approval
    @CompanyId  int,
    @Id         bigint,
    @Action     tinyint,
    @Comment    nvarchar(500) = NULL,
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Aprobarea notei de credit (02.03, V6 3.8), pe ciorna: @Action 1 cererea autorului (nivelul cerut dupa regulile de tip 3; fara nivel cerut nota nu
    -- asteapta nimic), 2 aprobarea, 3 respingerea. Nota din retur verificat (FS-RC) nu cere aprobare. Cel care a cerut aprobarea nu decide (52724);
    -- aprobatorul are o regula de nivel cel putin egal cu cel cerut (52227); nota trebuie sa astepte aprobarea (52201). Deciziile intra in jurnalul
    -- aprobarilor (DocumentType 7). Doar ciorna (52504). Lipsa (52020); versiune diferita (52017). Intoarce starea aprobarii si versiunea.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Current binary(8), @Approval tinyint, @Required tinyint, @Net decimal(19,4), @Kind tinyint, @Requester int;
    SELECT @Status = [Status], @Current = RowVersion, @Approval = ApprovalStatus, @Required = RequiredApprovalLevel, @Net = ABS(NetAmountRon),
           @Kind = CreditKind, @Requester = ApprovalRequestedBy
    FROM sales.SalesInvoice WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId AND IsReversal = 1;
    IF @Status IS NULL
        THROW 52020, N'Nota de credit nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Nota de credit a fost schimbată de alt utilizator; reîncărcați datele.', 1;
    IF @Status <> 1
        THROW 52504, N'Nota de credit este deja validată.', 1;

    DECLARE @Plan TABLE (RequiredLevel tinyint NULL, ApproverLevel tinyint NULL);
    INSERT INTO @Plan EXEC sales.usp_Credit_ApprovalPlan @CompanyId = @CompanyId, @UserId = @UserId, @NetAmountRon = @Net;

    IF @Action = 1
    BEGIN
        SET @Required = CASE WHEN @Kind = 3 THEN NULL ELSE (SELECT RequiredLevel FROM @Plan) END;
        IF @Required IS NULL
            UPDATE sales.SalesInvoice SET ApprovalStatus = NULL, RequiredApprovalLevel = NULL, ApprovalRequestedBy = NULL, ApprovalRequestedAt = NULL,
                ApprovedBy = NULL, ApprovedAt = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
        ELSE
        BEGIN
            UPDATE sales.SalesInvoice SET ApprovalStatus = 1, RequiredApprovalLevel = @Required, ApprovalRequestedBy = @UserId,
                ApprovalRequestedAt = SYSUTCDATETIME(), ApprovedBy = NULL, ApprovedAt = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
            INSERT INTO sales.SalesApproval (CompanyId, DocumentType, DocumentId, Revision, RequiredLevel, [Action], NetAmountRon, Comment, ActorId)
            VALUES (@CompanyId, 7, @Id, 0, @Required, 1, @Net, NULLIF(LTRIM(RTRIM(@Comment)), N''), @UserId);
        END;
    END
    ELSE IF @Action IN (2, 3)
    BEGIN
        IF ISNULL(@Approval, 0) <> 1
            THROW 52201, N'Nota de credit nu așteaptă aprobarea.', 1;
        IF @Requester = @UserId
            THROW 52724, N'Nu puteți aproba sau respinge propria notă de credit.', 1;
        IF ISNULL((SELECT ApproverLevel FROM @Plan), 0) < ISNULL(@Required, 1)
            THROW 52227, N'Nivelul dumneavoastră de aprobare nu acoperă valoarea notei de credit.', 1;

        INSERT INTO sales.SalesApproval (CompanyId, DocumentType, DocumentId, Revision, RequiredLevel, [Action], NetAmountRon, Comment, ActorId)
        VALUES (@CompanyId, 7, @Id, 0, ISNULL(@Required, 1), @Action, @Net, NULLIF(LTRIM(RTRIM(@Comment)), N''), @UserId);
        UPDATE sales.SalesInvoice
        SET ApprovalStatus = @Action, ApprovedBy = CASE WHEN @Action = 2 THEN @UserId END, ApprovedAt = CASE WHEN @Action = 2 THEN SYSUTCDATETIME() END,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
    END
    ELSE
        THROW 52018, N'Acțiune de aprobare necunoscută.', 1;

    COMMIT;
    SELECT Id, Number, [Status], ApprovalStatus, RequiredApprovalLevel, RowVersion FROM sales.SalesInvoice WHERE Id = @Id;
END;
