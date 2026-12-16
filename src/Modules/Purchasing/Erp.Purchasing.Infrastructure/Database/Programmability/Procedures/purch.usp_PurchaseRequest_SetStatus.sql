CREATE OR ALTER PROCEDURE purch.usp_PurchaseRequest_SetStatus
    @CompanyId int,
    @Id        bigint,
    @Action    tinyint,
    @Reason    nvarchar(500) = NULL,
    @UserId    int
AS
BEGIN
    -- Retragerea de catre autor (Action 1: „De aprobat” → ciorna, aprobarile se pierd) si anularea (Action 2: din ciorna sau aprobat, cat nicio linie nu e in
    -- necesar, A2 3.1.1; altfel 53102). Dupa retragere liniile revin la cantitatea solicitata, iar valoarea o scrie aplicatia (usp_PurchaseRequest_SetValue).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT [Status] FROM purch.PurchaseRequest WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 53017, N'Referatul nu există.', 1;
    DECLARE @NewStatus tinyint;
    IF @Action = 1
    BEGIN
        IF @Status <> 2
            THROW 53104, N'Doar un referat „De aprobat” se retrage.', 1;
        SET @NewStatus = 1;
        UPDATE purch.PurchaseRequest SET [Status] = 1, CurrentLevel = 0, RequiredLevel = 0, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id AND CompanyId = @CompanyId;
        UPDATE purch.PurchaseRequestLine SET ApprovedQty = NULL, LineStatus = 1, RejectReason = NULL WHERE RequestId = @Id;
    END
    ELSE
    BEGIN
        IF @Status NOT IN (1, 3)
           OR EXISTS (SELECT 1 FROM core.DocumentLink AS d JOIN purch.PurchaseRequestLine AS l ON l.Id = d.SourceLineId
                      WHERE d.SourceDocumentType = 'Purchasing.PurchaseRequest' AND l.RequestId = @Id AND d.State IN (1, 2))
            THROW 53102, N'Referatul se anulează doar din ciornă sau aprobat, cât nicio linie nu e în necesar.', 1;
        SET @NewStatus = 9;
        UPDATE purch.PurchaseRequest SET [Status] = 9, CancelReason = @Reason, ClosedAt = SYSUTCDATETIME(), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id AND CompanyId = @CompanyId;
    END;

    EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.PurchaseRequest', @DocumentId = @Id,
        @FromStatus = @Status, @ToStatus = @NewStatus, @Reason = @Reason, @UserId = @UserId;

    SELECT Id, ISNULL(Number, N'') AS Number, [Status], CurrentLevel, RequiredLevel, EstimatedValueRon, RowVersion FROM purch.PurchaseRequest WHERE Id = @Id AND CompanyId = @CompanyId;
END;
