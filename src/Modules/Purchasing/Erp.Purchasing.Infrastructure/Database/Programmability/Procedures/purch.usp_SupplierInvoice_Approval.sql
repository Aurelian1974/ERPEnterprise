CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_Approval
    @CompanyId int,
    @InvoiceId bigint,
    @Action    tinyint,
    @Decision  tinyint = NULL,
    @Comment   nvarchar(500) = NULL,
    @ActorId   int
AS
BEGIN
    -- Aprobarea facturii de furnizor (02.04, A5 4.5), un nivel: @Action 1 trimiterea (ciorna -> In aprobare), 2 decizia aprobatorului (@Decision 1 aprobata, 2 returnata,
    -- 3 respinsa; factura revine in ciorna, iar cea validata de urgenta isi pastreaza starea), 3 retragerea de catre cel care a trimis-o. Cine poate aproba (responsabilul
    -- centrului de cost cu partea cea mai mare sau dreptul de decizie) verifica handlerul; aici: autorul si cel care a trimis nu aproba (53419). Starea nepotrivita: 53403;
    -- lipsa: 53017. Fiecare schimbare de stare intra in jurnalul starilor, cu comentariul. Intoarce ApprovalStatus.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Approval tinyint, @CreatedBy int, @SubmittedBy int;
    SELECT @Status = [Status], @Approval = ApprovalStatus, @CreatedBy = CreatedBy, @SubmittedBy = SubmittedBy
    FROM purch.SupplierInvoice WITH (UPDLOCK, HOLDLOCK) WHERE Id = @InvoiceId AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 53017, N'Factura nu există.', 1;

    SET @Comment = NULLIF(LTRIM(RTRIM(@Comment)), N'');
    DECLARE @NewStatus tinyint = @Status, @NewApproval tinyint = @Approval;

    IF @Action = 1
    BEGIN
        IF @Status <> 1 OR @Approval NOT IN (0, 3)
            THROW 53403, N'Doar o ciornă neaprobată se trimite spre aprobare.', 1;
        SELECT @NewStatus = 2, @NewApproval = 1;
        UPDATE purch.SupplierInvoice
        SET [Status] = 2, ApprovalStatus = 1, RequiredApprovalLevel = 1, CurrentApprovalLevel = 1, SubmittedAt = SYSUTCDATETIME(), SubmittedBy = @ActorId,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        WHERE Id = @InvoiceId;
    END
    ELSE IF @Action = 2
    BEGIN
        IF @Approval <> 1 OR @Status NOT IN (2, 3)
            THROW 53403, N'Factura nu așteaptă o aprobare.', 1;
        IF @Decision NOT IN (1, 2, 3)
            THROW 53016, N'Decizia nu este validă.', 1;
        IF @ActorId IN (@CreatedBy, ISNULL(@SubmittedBy, 0))
            THROW 53419, N'Autorul facturii sau cel care a trimis-o spre aprobare nu o poate aproba.', 1;
        SELECT @NewApproval = CASE @Decision WHEN 1 THEN 2 WHEN 2 THEN CASE WHEN @Status = 3 THEN 3 ELSE 0 END ELSE 3 END,
               @NewStatus = CASE WHEN @Status = 2 THEN 1 ELSE @Status END;
        UPDATE purch.SupplierInvoice
        SET [Status] = @NewStatus, ApprovalStatus = @NewApproval, CurrentApprovalLevel = NULL,
            RequiredApprovalLevel = CASE WHEN @NewApproval = 0 THEN NULL ELSE RequiredApprovalLevel END, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        WHERE Id = @InvoiceId;
    END
    ELSE IF @Action = 3
    BEGIN
        IF @Status <> 2 OR @Approval <> 1
            THROW 53403, N'Factura nu este în aprobare.', 1;
        IF @ActorId <> ISNULL(@SubmittedBy, @CreatedBy)
            THROW 53419, N'Doar cel care a trimis factura spre aprobare o poate retrage.', 1;
        SELECT @NewStatus = 1, @NewApproval = 0;
        UPDATE purch.SupplierInvoice
        SET [Status] = 1, ApprovalStatus = 0, RequiredApprovalLevel = NULL, CurrentApprovalLevel = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        WHERE Id = @InvoiceId;
    END
    ELSE
        THROW 53016, N'Acțiunea de aprobare nu este validă.', 1;

    -- Jurnalul starilor primeste doar schimbarile de stare (aprobarea facturii validate de urgenta o lasa validata; decizia ramane in audit).
    IF @NewStatus <> @Status
        EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.SupplierInvoice', @DocumentId = @InvoiceId,
            @FromStatus = @Status, @ToStatus = @NewStatus, @Reason = @Comment, @UserId = @ActorId;

    SELECT @NewApproval;
END;
