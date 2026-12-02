CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrder_Cancel
    @CompanyId int,
    @Id        bigint,
    @Reason    nvarchar(500),
    @ActorId   int
AS
BEGIN
    -- Anuleaza o comanda, cu motiv (02.04, A3 4.7). Din ciorna, „De aprobat” sau „Aprobata” anularea e libera; dupa trimitere, doar daca nicio linie nu are
    -- legaturi active sau in ciorna in aval (53206). Comanda inchisa sau deja anulata: 53201; fara motiv: 53016; lipseste: 53017. Legaturile ORDER ale
    -- comenzii (din necesar sau oferta) se dezactiveaza, deci liniile sursa redevin disponibile. O revizie in asteptarea aprobarii se renunta (versiunea
    -- veche se reface intai).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Pending tinyint, @WasSent bit;
    SELECT @Status = [Status], @Pending = PendingRevisionStatus, @WasSent = CASE WHEN SentAt IS NULL THEN 0 ELSE 1 END
    FROM purch.PurchaseOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 53017, N'Comanda nu există.', 1;
    IF @Status IN (4, 9)
        THROW 53201, N'O comandă închisă sau deja anulată nu se mai anulează.', 1;
    IF NULLIF(LTRIM(RTRIM(@Reason)), N'') IS NULL
        THROW 53016, N'Anularea cere un motiv.', 1;
    IF @WasSent = 1 AND EXISTS (SELECT 1 FROM core.DocumentLink AS d JOIN purch.PurchaseOrderLine AS l ON l.Id = d.SourceLineId
                                WHERE l.OrderId = @Id AND d.SourceDocumentType = 'Purchasing.PurchaseOrder' AND d.State IN (1, 2))
        THROW 53206, N'Comanda are avize, NIR-uri sau facturi legate; închideți restul în loc să o anulați.', 1;

    IF @Pending IS NOT NULL
        EXEC purch.usp_PurchaseOrder_RestoreRevision @CompanyId = @CompanyId, @Id = @Id, @ActorId = @ActorId;

    UPDATE purch.PurchaseOrder
    SET [Status] = 9, CancelledAt = SYSUTCDATETIME(), CancelReason = LTRIM(RTRIM(@Reason)), PendingRevisionStatus = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    WHERE Id = @Id;
    UPDATE s SET IsOpen = 0 FROM purch.PurchaseOrderSchedule AS s JOIN purch.PurchaseOrderLine AS l ON l.Id = s.LineId WHERE l.OrderId = @Id AND s.IsOpen = 1;

    DECLARE @Deactivated TABLE (LinkCount int);
    INSERT INTO @Deactivated EXEC core.usp_DocumentLink_SetState @DestDocumentType = 'Purchasing.PurchaseOrder', @DestDocumentId = @Id, @State = 0, @UserId = @ActorId;
    EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.PurchaseOrder', @DocumentId = @Id,
        @FromStatus = @Status, @ToStatus = 9, @Reason = @Reason, @UserId = @ActorId;

    SELECT Id, Number, [Status], PartnerId, @WasSent AS WasSent, RowVersion FROM purch.PurchaseOrder WHERE Id = @Id;
END;
